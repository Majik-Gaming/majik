namespace Majik.Server.Matches;

/// <summary>Telemetry shape retained for legacy report submissions.</summary>
public sealed record ClientTelemetryDto(
    string? Route,
    string? BuildSha,
    IReadOnlyList<string>? ConsoleErrors,
    IReadOnlyList<string>? RecentSignalR,
    object? PromptState);

public sealed record ReportIssueRequest(string Description, ClientTelemetryDto? Telemetry);

public sealed record ReportIssueResponse(Guid ReportId, int IssueNumber, string IssueUrl);

/// <summary>Legacy report availability. Retired intake always returns false.</summary>
public sealed record CanReportResponse(bool CanReport);
