using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Prismedia.Application.Assistant;

/// <summary>Local checks operate independently of paid search attempts and never enqueue replacements.</summary>
public interface IContentInspector {
    Task InspectAsync(CancellationToken token);
}

/// <summary>Spread inspections across the day. The finder binds each batch to its approving administrator.</summary>
public sealed class ContentInspectionWorker(IServiceScopeFactory scopes, ILogger<ContentInspectionWorker> log) : BackgroundService {
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken)) {
            try {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IContentInspector>().InspectAsync(stoppingToken);
            } catch (Exception error) when (!stoppingToken.IsCancellationRequested) {
                log.LogWarning("Local content inspection interrupted ({ErrorType}).", error.GetType().Name);
            }
        }
    }
}

/// <summary>Evidence from one attached episode. Multiple owners and shared files do not establish typical runtime.</summary>
public sealed record InspectedEpisode(int Number, double? Seconds, bool Shared);

/// <summary>Local leads for review only. Numbering gaps alone never create requests or override suppressions.</summary>
public static class ContentInspection {
    public static string? Season(IReadOnlyList<InspectedEpisode> episodes) {
        var groups = episodes.Where(e => e.Number > 0).GroupBy(e => e.Number).OrderBy(g => g.Key).ToArray();
        var notes = new List<string>();
        var unique = groups.Where(g => g.Count() == 1).Select(g => g.Single())
            .Where(e => !e.Shared && e.Seconds is > 0 && double.IsFinite(e.Seconds.Value)).ToArray();
        var median = SeriesAssessmentService.Median(unique.Select(e => e.Seconds));
        foreach (var duplicate in groups.Where(g => g.Count() > 1))
            notes.Add($"E{duplicate.Key:00} has {duplicate.Count()} entries");
        static string Duration(double seconds) => $"{Math.Floor(seconds / 60):0}:{Math.Floor(seconds % 60):00}";
        if (median > 0 && double.IsFinite(median)) {
            foreach (var item in unique.Where(e => e.Seconds < median * .8))
                notes.Add($"E{item.Number:00} runs {Duration(item.Seconds!.Value)} vs {Duration(median)} typical");
        }
        if (groups.Length >= 4 && !episodes.Any(e => e.Shared)) {
            var numbers = groups.Select(g => g.Key).ToArray();
            foreach (var (left, right) in numbers.Zip(numbers.Skip(1)).Where(pair => pair.Second - pair.First > 1)) {
                notes.Add(right - left == 2 ? $"No attached E{left + 1:00}" : $"No attached E{left + 1:00} to E{right - 1:00}");
            }
        }
        return notes.Count == 0 ? null : string.Join(" · ", notes.Take(8)) + (notes.Count > 8 ? $" · {notes.Count - 8} more" : "");
    }
}
