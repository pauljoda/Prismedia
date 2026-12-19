using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Prismedia.Application.Assistant;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>
/// Cross-process wake-ups over PostgreSQL LISTEN/NOTIFY. Notifications only shorten waits:
/// every waiter also times out and re-reads the database, so a lost notification costs latency,
/// never correctness.
/// </summary>
public sealed class PostgresAssistantRunSignal(NpgsqlDataSource dataSource, ILogger<PostgresAssistantRunSignal> logger)
    : BackgroundService, IAssistantRunSignal {
    private const string QueuedChannel = "prismedia_assistant_queued";
    private const string ChangedChannel = "prismedia_assistant_changed";
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> _changed = new();
    private TaskCompletionSource _queued = NewSource();

    /// <inheritdoc />
    public Task NotifyQueuedAsync(CancellationToken cancellationToken) => NotifyAsync(QueuedChannel, string.Empty, cancellationToken);

    /// <inheritdoc />
    public Task NotifyChangedAsync(Guid runId, CancellationToken cancellationToken) => NotifyAsync(ChangedChannel, runId.ToString("N"), cancellationToken);

    /// <inheritdoc />
    public Task WaitForQueuedAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        WaitAsync(Volatile.Read(ref _queued).Task, timeout, cancellationToken);

    /// <inheritdoc />
    public Task WaitForChangeAsync(Guid runId, TimeSpan timeout, CancellationToken cancellationToken) =>
        WaitAsync(_changed.GetOrAdd(runId, _ => NewSource()).Task, timeout, cancellationToken);

    /// <summary>Holds one listening connection open, reconnecting after failures.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        while (!stoppingToken.IsCancellationRequested) {
            try {
                await using var connection = await dataSource.OpenConnectionAsync(stoppingToken);
                connection.Notification += (_, args) => Dispatch(args.Channel, args.Payload);
                await using (var listen = new NpgsqlCommand($"LISTEN {QueuedChannel}; LISTEN {ChangedChannel};", connection)) {
                    await listen.ExecuteNonQueryAsync(stoppingToken);
                }
                while (!stoppingToken.IsCancellationRequested) await connection.WaitAsync(stoppingToken);
            } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                break;
            } catch (Exception exception) {
                logger.LogWarning(exception, "Assistant notification listener disconnected; retrying.");
                try { await Task.Delay(ReconnectDelay, stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }
    }

    private void Dispatch(string channel, string payload) {
        if (channel == QueuedChannel) {
            Interlocked.Exchange(ref _queued, NewSource()).TrySetResult();
        } else if (channel == ChangedChannel && Guid.TryParseExact(payload, "N", out var runId) && _changed.TryRemove(runId, out var source)) {
            source.TrySetResult();
        }
    }

    private async Task NotifyAsync(string channel, string payload, CancellationToken cancellationToken) {
        try {
            await using var command = dataSource.CreateCommand("SELECT pg_notify(@channel, @payload)");
            command.Parameters.AddWithValue("channel", channel);
            command.Parameters.AddWithValue("payload", payload);
            await command.ExecuteNonQueryAsync(cancellationToken);
        } catch (Exception exception) when (exception is not OperationCanceledException) {
            logger.LogDebug(exception, "Assistant notification on {Channel} failed; listeners will poll.", channel);
        }
    }

    private static async Task WaitAsync(Task signal, TimeSpan timeout, CancellationToken cancellationToken) {
        try {
            await signal.WaitAsync(timeout, cancellationToken);
        } catch (TimeoutException) {
            // Waiters always re-check state after a timeout.
        }
    }

    private static TaskCompletionSource NewSource() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
