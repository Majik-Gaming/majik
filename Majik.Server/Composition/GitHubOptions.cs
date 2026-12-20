namespace Majik.Server.Composition;

/// <summary>Inbound webhook settings for the repository that holds historical reports.</summary>
public sealed class GitHubOptions
{
    public const string SectionName = "GitHub";

    public string? RepositoryOwner { get; set; }
    public string? RepositoryName { get; set; }

    /// <summary>Shared secret for verifying inbound GitHub webhook deliveries
    /// (X-Hub-Signature-256). Server-only (Render env: GitHub__WebhookSecret).
    /// When unset, the webhook endpoint returns 503 — never crashes.</summary>
    public string? WebhookSecret { get; set; }
}
