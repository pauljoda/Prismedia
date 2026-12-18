using Prismedia.Contracts.System;

namespace Prismedia.Application.Security;

/// <summary>An account can shorten, but never extend, the server's sliding session lifetime.</summary>
public sealed record DeviceCleanupPolicy {
    public const int DefaultDays = 60;
    public const int MaximumDays = 90;

    public bool Enabled { get; }
    public int Days { get; }

    public DeviceCleanupPolicy(bool enabled = false, int days = DefaultDays) {
        if (days is < 1 or > MaximumDays) {
            throw new SecurityProblemException(ApiProblemCodes.InvalidDeviceCleanupDays,
                $"Choose an inactivity period between 1 and {MaximumDays} days.");
        }

        Enabled = enabled;
        Days = days;
    }

    /// <summary>Sessions older than this instant require a fresh login.</summary>
    public DateTimeOffset Cutoff(DateTimeOffset now) => now.AddDays(-(Enabled ? Days : MaximumDays));
}

/// <summary>Active devices and their shared inactivity preference.</summary>
public sealed record AccountDevices(IReadOnlyList<UserSession> Items, DeviceCleanupPolicy Cleanup);
