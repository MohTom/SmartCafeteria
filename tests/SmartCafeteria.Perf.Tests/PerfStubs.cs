using SmartCafeteria.Core.Configuration;
using SmartCafeteria.Core.Enums;
using SmartCafeteria.Core.Interfaces;
using SmartCafeteria.Core.Models;

namespace SmartCafeteria.Perf.Tests;

internal sealed class PerfCurrentUser : ICurrentUserContext
{
    public User? CurrentUser { get; } = new User
    {
        Id = "perf-admin",
        Username = "perf-admin",
        FullName = "Perf Admin",
        Role = UserRole.Admin,
        IsActive = true
    };

    public bool IsActiveAdmin => true;
}

internal sealed class PerfTicketConfigStore : ITicketConfigStore
{
    private readonly TicketPrintConfig _config = new() { EnforceInventoryTracking = true };

    public string ConfigPath => "perf-printer.json";
    public TicketPrintConfig Load() => _config;
    public void Save(TicketPrintConfig config) { }
}
