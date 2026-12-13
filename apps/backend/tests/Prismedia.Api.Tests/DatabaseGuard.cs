using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace Prismedia.Api.Tests;

/// <summary>
/// Keeps API test hosts off the developer's own database. The API's settings files name a real local
/// database, so any service a test forgets to replace would otherwise read from and write to it.
/// </summary>
internal sealed class DatabaseGuard : IDeveloperPageExceptionFilter {
    /// <summary>
    /// Socket directory that never exists. Npgsql repeats it in the connection error, so the name is the
    /// explanation a failing test shows.
    /// </summary>
    internal const string BlockedHost = "/api-tests-must-replace-services-that-use-the-database";

    /// <summary>
    /// Runs before any test in this assembly. <c>DATABASE_URL</c> takes precedence over the settings files,
    /// which covers every host, including a plain <c>WebApplicationFactory</c> with no shared setup.
    /// </summary>
    [ModuleInitializer]
    internal static void BlockConfiguredDatabase() =>
        Environment.SetEnvironmentVariable(
            "DATABASE_URL",
            $"Host={BlockedHost};Database=none;Username=none;Password=none");

    /// <summary>
    /// Fails the test's request with the connection error and its stack trace instead of an unexplained 500.
    /// When a filter throws, the developer exception page rethrows the original exception with its trace intact.
    /// </summary>
    public Task HandleExceptionAsync(ErrorContext errorContext, Func<ErrorContext, Task> next) {
        for (var exception = errorContext.Exception; exception is not null; exception = exception.InnerException) {
            if (exception is NpgsqlException) {
                throw new InvalidOperationException("An API test reached the blocked database.", errorContext.Exception);
            }
        }

        return next(errorContext);
    }
}
