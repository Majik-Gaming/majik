using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Xunit;

namespace Majik.Bot.Tests.FullGameGate;

[Trait("Category", "Guard")]
public sealed class GateProjectDraftStateTests
{
    private const int LegacyIssue = 3899;
    private static readonly ProjectDraftIdentity Draft = new("PVTI_fixture-row", "DI_fixture-draft", 4_000_000_123);

    private const string CompleteResponse = """
        {"data":{"node":{
          "__typename":"ProjectV2Item","id":"PVTI_fixture-row","fullDatabaseId":"4000000123","type":"DRAFT_ISSUE","isArchived":false,
          "project":{"id":"PVT_kwHOABvwFM4BtmW6","number":4,"public":true,"owner":{"__typename":"User","login":"bg9m9r"}},
          "content":{"__typename":"DraftIssue","id":"DI_fixture-draft"},
          "status":{"__typename":"ProjectV2ItemFieldSingleSelectValue","optionId":"98236657","name":"Done",
            "field":{"__typename":"ProjectV2SingleSelectField","id":"PVTSSF_lAHOABvwFM4BtmW6zhrvFFw","name":"Status"}}
        }}}
        """;

    [Theory]
    [InlineData("98236657", "Done", false)]
    [InlineData("f75ad846", "Backlog", true)]
    [InlineData("b7f748e5", "Ready", true)]
    [InlineData("47fc9ee4", "In progress", true)]
    [InlineData("2b6e7d21", "In review", true)]
    [InlineData("f48d7690", "Blocked", true)]
    public void ADirectDraftReadsAndCachesItsConfiguredStatus(string optionId, string name, bool open)
    {
        var response = JsonNode.Parse(CompleteResponse)!;
        var status = response["data"]!["node"]!["status"]!;
        status["optionId"] = optionId;
        status["name"] = name;
        var github = new FakeGitHub((_, _) => Json(response.ToJsonString()));
        var states = Reader(github);

        states.ProblemWith(Draft).Should().BeNull();
        states.IsOpen(Draft).Should().Be(open);
        states.IsOpen(Draft).Should().Be(open);
        states.ProblemWith(Draft).Should().BeNull();

        var request = github.Requests.Should().ContainSingle().Which;
        request.Method.Should().Be(HttpMethod.Post);
        request.Path.Should().Be("/graphql");
        request.AuthScheme.Should().Be("Bearer");
        var query = JsonNode.Parse(request.Body)!;
        query["variables"]!["id"]!.GetValue<string>().Should().Be(Draft.ItemNodeId);
        query["query"]!.GetValue<string>().Should().Contain("node(id: $id)").And.Contain("fullDatabaseId")
            .And.Contain("fieldValueByName(name: \"Status\")").And.NotContain("title").And.NotContain("body");
    }

    [Fact]
    public void AnExplicitMappingTakesPrecedenceOverTheOpenListingAndSharesTheDirectCache()
    {
        var github = new FakeGitHub((path, _) => path == "/graphql" ? Json(CompleteResponse) : Json("[{\"number\":3899},{\"number\":3902}]"));
        var states = MappedReader(github);
        var gone = new GoneEntry("nochange", "fixture", LegacyIssue);

        states.ReadOpenItems();
        var verdict = GateAllowListPolicy.Judge([], [gone], states.IsOpen, unreadableFails: true, whyUnread: states.ProblemWith);

        verdict.Failures.Should().ContainSingle().Which.Should().StartWith("STALE ").And.Contain("#3899 is closed");
        verdict.Warnings.Should().BeEmpty();
        states.IsOpen(Draft).Should().BeFalse();
        states.IsOpen(3902).Should().BeTrue();
        github.Requests.Select(r => r.Path).Should().Equal("/repos/Majik-Gaming/majik/issues?state=open&per_page=100&page=1", "/graphql");
    }

    [Fact]
    public void TheCacheRequiresBothTheDraftAndTheRowEvenWhenTheItemNodeMatches()
    {
        var github = new FakeGitHub((_, _) => Json(CompleteResponse));
        var states = Reader(github);

        states.IsOpen(Draft).Should().BeFalse();
        states.IsOpen(Draft with { DraftNodeId = "DI_stale" }).Should().BeNull();
        states.IsOpen(Draft with { RowId = Draft.RowId + 1 }).Should().BeNull();
        states.IsOpen(Draft).Should().BeFalse();

        github.Requests.Select(r => r.Path).Should().Equal("/graphql", "/graphql", "/graphql");
    }

    [Theory]
    [InlineData("data.node", "null")]
    [InlineData("data.node", "[]")]
    [InlineData("data.node.__typename", "\"Issue\"")]
    [InlineData("data.node.id", "\"PVTI_wrong\"")]
    [InlineData("data.node.fullDatabaseId", "\"4000000124\"")]
    [InlineData("data.node.fullDatabaseId", "4000000123")]
    [InlineData("data.node.type", "\"ISSUE\"")]
    [InlineData("data.node.type", "\"PULL_REQUEST\"")]
    [InlineData("data.node.isArchived", "true")]
    [InlineData("data.node.isArchived", null)]
    [InlineData("data.node.content", "null")]
    [InlineData("data.node.content.__typename", "\"Issue\"")]
    [InlineData("data.node.content.id", "\"DI_wrong\"")]
    [InlineData("data.node.project.id", "\"PVT_wrong\"")]
    [InlineData("data.node.project.number", "5")]
    [InlineData("data.node.project.public", "false")]
    [InlineData("data.node.project.public", null)]
    [InlineData("data.node.project.owner.__typename", "\"Organization\"")]
    [InlineData("data.node.project.owner.login", "\"fixture-owner\"")]
    [InlineData("data.node.status", "null")]
    [InlineData("data.node.status.__typename", "\"ProjectV2ItemFieldTextValue\"")]
    [InlineData("data.node.status.field.__typename", "\"ProjectV2Field\"")]
    [InlineData("data.node.status.field.id", "\"PVTSSF_wrong\"")]
    [InlineData("data.node.status.field.name", "\"Priority\"")]
    [InlineData("data.node.status.optionId", "\"unknown\"")]
    [InlineData("data.node.status.optionId", "\"47fc9ee4\"")]
    [InlineData("data.node.status.name", "\"Ready\"")]
    [InlineData("errors", "[]")]
    [InlineData("errors", "[{\"message\":\"private fixture detail\"}]")]
    public void AConflictingOrIncompleteAnswerIsUnknownAndNeverUsesTheOldIssue(string path, string? json)
    {
        var response = JsonNode.Parse(CompleteResponse)!;
        var segments = path.Split('.');
        var target = (JsonObject)segments[..^1].Aggregate(response, (node, segment) => node[segment]!);
        if (json is null) target.Remove(segments[^1]);
        else target[segments[^1]] = JsonNode.Parse(json);
        var github = new FakeGitHub((_, _) => Json(response.ToJsonString()));
        var states = MappedReader(github);

        states.IsOpen(LegacyIssue).Should().BeNull();
        states.IsOpen(Draft).Should().BeNull();
        states.ProblemWith(LegacyIssue).Should().NotBeNullOrWhiteSpace().And.NotContain("private fixture detail");
        github.Requests.Select(r => r.Path).Should().Equal("/graphql");
    }

    [Theory]
    [InlineData("\"public\":true,\"public\":false")]
    [InlineData("\"public\":false,\"public\":true")]
    [InlineData("\"public\":true,\"public\":true")]
    public void DuplicatedPropertiesAreInvalidJson(string duplicated)
    {
        var response = CompleteResponse.Replace("\"public\":true", duplicated, StringComparison.Ordinal);
        var github = new FakeGitHub((_, _) => Json(response));
        var states = MappedReader(github);

        states.IsOpen(LegacyIssue).Should().BeNull();
        states.ProblemWith(LegacyIssue).Should().Be("GitHub returned invalid JSON");
        github.Requests.Select(r => r.Path).Should().Equal("/graphql", "/graphql", "/graphql");
    }

    [Theory]
    [InlineData("\"id\":\"PVTI_fixture-row\"", "\"id\":\"\\uD800\"")]
    [InlineData("\"id\":\"DI_fixture-draft\"", "\"id\":\"\\uDC00\"")]
    [InlineData("\"fullDatabaseId\":\"4000000123\"", "\"fullDatabaseId\":\"4000000123\\uD800\"")]
    [InlineData("\"public\":true", "\"public\":\"\\uD800\"")]
    [InlineData("\"login\":\"bg9m9r\"", "\"login\":\"\\uDC00\"")]
    [InlineData("\"name\":\"Status\"", "\"name\":\"\\uD800\"")]
    [InlineData("\"optionId\":\"98236657\"", "\"optionId\":\"\\uDC00\"")]
    [InlineData("\"name\":\"Done\"", "\"name\":\"Done\\uD800\"")]
    public void InvalidUnicodeInEvidenceIsUnknown(string good, string malformed)
    {
        CompleteResponse.Should().Contain(good);
        var response = CompleteResponse.Replace(good, malformed, StringComparison.Ordinal);
        var github = new FakeGitHub((_, _) => Json(response));
        var states = MappedReader(github);

        states.IsOpen(LegacyIssue).Should().BeNull();
        states.ProblemWith(LegacyIssue).Should().NotBeNullOrWhiteSpace();
        github.Requests.Select(r => r.Path).Should().Equal("/graphql");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnknownMappedDraftsUseTheExistingGatePolicy(bool strict)
    {
        var github = new FakeGitHub((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound));
        var states = MappedReader(github);
        var gone = new GoneEntry("nochange", "fixture", LegacyIssue);

        var verdict = GateAllowListPolicy.Judge([], [gone], states.IsOpen, strict, states.ProblemWith);

        (strict ? verdict.Failures : verdict.Warnings).Should().ContainSingle().Which.Should().StartWith("UNREADABLE ").And.Contain("HTTP 404");
        (strict ? verdict.Warnings : verdict.Failures).Should().BeEmpty();
        github.Requests.Select(r => r.Path).Should().Equal("/graphql");
    }

    [Fact]
    public void AuthenticationAndValidIdentityAreRequiredBeforeSendingAQuery()
    {
        var github = new FakeGitHub((_, _) => Json(CompleteResponse));
        var unauthenticated = MappedReader(github, token: null);
        var states = Reader(github);

        unauthenticated.IsOpen(LegacyIssue).Should().BeNull();
        unauthenticated.ProblemWith(LegacyIssue).Should().Contain("requires authentication");
        states.IsOpen(Draft with { ItemNodeId = "DI_wrong" }).Should().BeNull();
        states.IsOpen(Draft with { DraftNodeId = "PVTI_wrong" }).Should().BeNull();
        states.IsOpen(Draft with { RowId = -1 }).Should().BeNull();
        states.IsOpen(default(ProjectDraftIdentity)).Should().BeNull();
        github.Requests.Should().BeEmpty();
    }

    [Fact]
    public void AnIssueNumberInAnotherRepositoryDoesNotUseTheEngineMapping()
    {
        var github = new FakeGitHub((_, _) => Json("{\"state\":\"open\"}"));
        var states = Reader(github, repository: "other/repo", mappings: new Dictionary<int, ProjectDraftIdentity> { [LegacyIssue] = Draft });

        states.IsOpen(LegacyIssue).Should().BeTrue();
        github.Requests.Select(r => r.Path).Should().Equal("/repos/other/repo/issues/3899");
    }

    [Fact]
    public void AProjectReadOutageDoesNotBlockAnUnmappedIssue()
    {
        var github = new FakeGitHub((path, _) => path == "/graphql"
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Json("{\"state\":\"open\"}"));
        var states = MappedReader(github);

        states.IsOpen(LegacyIssue).Should().BeNull();
        states.ProblemWith(LegacyIssue).Should().Contain("503");
        states.IsOpen(Draft with { RowId = Draft.RowId + 1 }).Should().BeNull();
        states.IsOpen(3902).Should().BeTrue();
        github.Requests.Select(r => r.Path).Should().Equal("/graphql", "/graphql", "/graphql", "/repos/Majik-Gaming/majik/issues/3902");
    }

    private static GitHubIssueState MappedReader(FakeGitHub github, string? token = "fixture-token") =>
        Reader(github, token: token, mappings: new Dictionary<int, ProjectDraftIdentity> { [LegacyIssue] = Draft });

    private static GitHubIssueState Reader(FakeGitHub github, string repository = LegacyGateIssues.Repository,
        string? token = "fixture-token", IReadOnlyDictionary<int, ProjectDraftIdentity>? mappings = null) =>
        new(github, repository, token, attempts: 3, wait: _ => { }, projectDrafts: mappings);

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private sealed class FakeGitHub(Func<string, int, HttpResponseMessage> answer) : HttpMessageHandler
    {
        internal List<(string Path, HttpMethod Method, string? AuthScheme, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            var body = request.Content is { } content ? await content.ReadAsStringAsync(cancellationToken) : "";
            Requests.Add((path, request.Method, request.Headers.Authorization?.Scheme, body));
            return answer(path, Requests.Count);
        }
    }
}
