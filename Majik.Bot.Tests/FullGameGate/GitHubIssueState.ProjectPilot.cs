using System.Globalization;
using System.Text.Json;

namespace Majik.Bot.Tests.FullGameGate;

public sealed partial class GitHubIssueState
{
    private const string PilotAliasResource = "Majik.Bot.Tests.FullGameGate.project-gate-pilot-aliases.json";
    private static ReadOnlySpan<int> PilotIssueNumbers => [3606, 3661, 3902];

    internal bool ProjectPilotActive => _projectHttp is not null;

    private static GitHubIssueState CreateShared()
    {
        var repository = Environment.GetEnvironmentVariable("GITHUB_REPOSITORY") is { Length: > 0 } r
            ? r : LegacyGateIssues.Repository;
        var legacyToken = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        var attempts = InCi ? 3 : 1;
        if (!ProjectPilotRequested(Environment.GetEnvironmentVariable))
            return new(new HttpClientHandler(), repository, legacyToken, attempts, Thread.Sleep);

        var projectToken = RequirePilotCredential(Environment.GetEnvironmentVariable("MAJIK_PROJECT_READ_TOKEN"), legacyToken);
        using var manifest = typeof(GitHubIssueState).Assembly.GetManifestResourceStream(PilotAliasResource);
        var aliases = ReadPilotAliases(manifest);
        var projectClient = CreateClient(new HttpClientHandler { AllowAutoRedirect = false }, projectToken);
        return new(new HttpClientHandler(), repository, legacyToken, attempts, Thread.Sleep, aliases, projectClient);
    }

    internal static bool ProjectPilotRequested(Func<string, string?> environment)
    {
        var flag = environment("MAJIK_PROJECT_GATE_PILOT");
        if (string.IsNullOrEmpty(flag)) return false;
        if (flag != "1" || environment("GITHUB_ACTIONS") != "true" || environment("GITHUB_EVENT_NAME") != "workflow_dispatch"
            || environment("GITHUB_REPOSITORY") != LegacyGateIssues.Repository || environment("GITHUB_REF") != "refs/heads/main")
            throw new InvalidOperationException("The Project gate pilot requires an explicit dispatch on Majik-Gaming/majik main.");
        return true;
    }

    internal static string RequirePilotCredential(string? projectToken, string? legacyToken)
    {
        if (!ValidBearer(legacyToken))
            throw new InvalidOperationException("The Project gate pilot requires GITHUB_TOKEN for unmapped issues.");
        if (!ValidBearer(projectToken) || projectToken == legacyToken)
            throw new InvalidOperationException("The Project gate pilot requires a distinct MAJIK_PROJECT_READ_TOKEN environment secret.");
        return projectToken!;
    }

    private static bool ValidBearer(string? token) =>
        token is { Length: > 0 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    internal static IReadOnlyDictionary<int, ProjectDraftIdentity> ReadPilotAliases(Stream? manifest)
    {
        if (manifest is null) throw InvalidPilotAliases();
        try
        {
            using var json = JsonDocument.Parse(manifest, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = json.RootElement;
            var version = Property(root, "version");
            var aliases = Property(root, "aliases");
            if (!HasFields(root, "version", "aliases") || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var schema) || schema != 1 || aliases.ValueKind != JsonValueKind.Array
                || aliases.GetArrayLength() != PilotIssueNumbers.Length)
                throw InvalidPilotAliases();

            var mapped = new Dictionary<int, ProjectDraftIdentity>();
            var itemIds = new HashSet<string>(StringComparer.Ordinal);
            var draftIds = new HashSet<string>(StringComparer.Ordinal);
            var rows = new HashSet<long>();
            foreach (var alias in aliases.EnumerateArray())
            {
                var issue = Property(alias, "number");
                var row = StringProperty(alias, "row");
                if (!HasFields(alias, "repo", "number", "item", "draft", "row")
                    || StringProperty(alias, "repo") != LegacyGateIssues.Repository || issue.ValueKind != JsonValueKind.Number
                    || !issue.TryGetInt32(out var number) || !PilotIssueNumbers.Contains(number)
                    || !long.TryParse(row, NumberStyles.None, CultureInfo.InvariantCulture, out var rowId)
                    || row != rowId.ToString(CultureInfo.InvariantCulture))
                    throw InvalidPilotAliases();

                var identity = new ProjectDraftIdentity(StringProperty(alias, "item") ?? "", StringProperty(alias, "draft") ?? "", rowId);
                if (!identity.IsValid || !itemIds.Add(identity.ItemNodeId) || !draftIds.Add(identity.DraftNodeId)
                    || !rows.Add(rowId) || !mapped.TryAdd(number, identity))
                    throw InvalidPilotAliases();
            }

            return mapped;
        }
        catch (Exception error) when (error is JsonException or IOException or InvalidOperationException)
        {
            throw InvalidPilotAliases();
        }
    }

    // The aliases are checked even if a seeded run reaches their entries and the allow-list never asks for their status.
    internal int[] UnreadablePilotAliases() => ProjectPilotActive
        ? [.. _projectDrafts!.Keys.Order().Where(number => IsOpen(number) is null)] : [];

    private static bool HasFields(JsonElement value, params string[] fields) => value.ValueKind == JsonValueKind.Object
        && value.EnumerateObject().Count() == fields.Length && fields.All(name => value.TryGetProperty(name, out _));

    private static InvalidOperationException InvalidPilotAliases() =>
        new("The Project gate pilot aliases are missing or invalid for the three reviewed issues.");
}
