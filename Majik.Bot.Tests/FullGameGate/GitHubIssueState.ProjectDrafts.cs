using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Majik.Bot.Tests.FullGameGate;

/// <summary>The Project item node, its draft content node, and the numeric row in its Project URL.</summary>
internal readonly record struct ProjectDraftIdentity(string ItemNodeId, string DraftNodeId, long RowId)
{
    internal bool IsValid => RowId > 0 && IsNodeId(ItemNodeId, "PVTI_") && IsNodeId(DraftNodeId, "DI_");

    private static bool IsNodeId(string? id, string prefix) => id is not null && id.Length > prefix.Length
        && id.StartsWith(prefix, StringComparison.Ordinal) && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
}

public sealed partial class GitHubIssueState
{
    private const string ProjectId = "PVT_kwHOABvwFM4BtmW6";
    private const string Owner = "bg9m9r";
    private const int ProjectNumber = 4;
    private const string StatusFieldId = "PVTSSF_lAHOABvwFM4BtmW6zhrvFFw";
    private const string StatusFieldName = "Status";

    private const string ProjectDraftQuery = """
        query GateProjectDraftState($id: ID!) {
          node(id: $id) {
            __typename
            ... on ProjectV2Item {
              id
              fullDatabaseId
              type
              isArchived
              project { id number public owner { __typename ... on User { login } } }
              content { __typename ... on DraftIssue { id } }
              status: fieldValueByName(name: "Status") {
                __typename
                ... on ProjectV2ItemFieldSingleSelectValue {
                  optionId
                  name
                  field { __typename ... on ProjectV2SingleSelectField { id name } }
                }
              }
            }
          }
        }
        """;

    private readonly ConcurrentDictionary<ProjectDraftIdentity, Lazy<(bool? IsOpen, string? Problem)>> _draftCache = new();
    private string? _projectReadOutage;

    internal bool? IsOpen(ProjectDraftIdentity draft) => _draftCache.GetOrAdd(draft,
        key => new Lazy<(bool?, string?)>(() => ReadProjectDraft(key))).Value.IsOpen;

    internal string? ProblemWith(ProjectDraftIdentity draft) =>
        _draftCache.TryGetValue(draft, out var state) && state.IsValueCreated ? state.Value.Problem : null;

    private (bool? IsOpen, string? Problem) ReadProjectDraft(ProjectDraftIdentity draft)
    {
        if (!draft.IsValid) return (null, "the Project draft identity is invalid");
        if ((_projectHttp ?? _http).DefaultRequestHeaders.Authorization is null)
            return (null, "the GitHub GraphQL API requires authentication to read Project drafts");

        var body = GetGraph(ProjectDraftQuery, draft.ItemNodeId, ref _projectReadOutage, out var problem, _projectHttp);
        if (body is null) return (null, problem);

        using var doc = JsonDocument.Parse(body);
        if (Property(doc.RootElement, "errors").ValueKind != JsonValueKind.Undefined)
            return (null, "GitHub GraphQL reported an error retrieving the Project draft");

        var item = Property(Property(doc.RootElement, "data"), "node");
        if (!MatchesDraft(item, draft))
            return (null, "the GitHub GraphQL answer did not identify the requested unarchived draft on public Project 4");

        var status = Property(item, "status");
        var field = Property(status, "field");
        if (StringProperty(status, "__typename") == "ProjectV2ItemFieldSingleSelectValue"
            && StringProperty(field, "__typename") == "ProjectV2SingleSelectField"
            && StringProperty(field, "id") == StatusFieldId
            && StringProperty(field, "name") == StatusFieldName)
        {
            var state = (StringProperty(status, "optionId"), StringProperty(status, "name")) switch
            {
                ("98236657", "Done") => false,
                ("f75ad846", "Backlog") or ("b7f748e5", "Ready") or ("47fc9ee4", "In progress")
                    or ("2b6e7d21", "In review") or ("f48d7690", "Blocked") => true,
                _ => (bool?)null,
            };
            if (state is not null) return (state, null);
        }

        return (null, "the GitHub GraphQL answer has no recognized Project draft Status");
    }

    private static bool MatchesDraft(JsonElement item, ProjectDraftIdentity draft)
    {
        var project = Property(item, "project");
        var owner = Property(project, "owner");
        var number = Property(project, "number");
        var content = Property(item, "content");
        // GitHub encodes the full database ID (BigInt) as a decimal JSON string.
        return StringProperty(item, "__typename") == "ProjectV2Item"
            && StringProperty(item, "id") == draft.ItemNodeId
            && StringProperty(item, "fullDatabaseId") == draft.RowId.ToString(CultureInfo.InvariantCulture)
            && StringProperty(item, "type") == "DRAFT_ISSUE"
            && Property(item, "isArchived").ValueKind == JsonValueKind.False
            && StringProperty(content, "__typename") == "DraftIssue"
            && StringProperty(content, "id") == draft.DraftNodeId
            && StringProperty(project, "id") == ProjectId
            && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out var actualNumber) && actualNumber == ProjectNumber
            && Property(project, "public").ValueKind == JsonValueKind.True
            && StringProperty(owner, "__typename") == "User"
            && StringProperty(owner, "login") == Owner;
    }
}
