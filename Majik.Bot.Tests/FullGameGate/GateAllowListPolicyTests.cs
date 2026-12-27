using System.Net;
using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Majik.Bot.Tests.FullGameGate;

/// <summary>
/// #4199 — the gate's rule for allow-list entries, for both lists: NEW fails;
/// GONE warns while its item is open. A closed item (stale) and an unreadable one
/// fail the daily gate and only warn in every other run (#6206), because an item
/// changes on the board and not with a pull request.
/// Main pushes write every GONE entry for the summary and artifact.
/// </summary>
[Trait("Category", "Guard")]
public sealed class GateAllowListPolicyTests
{
    private static readonly Func<int, bool?> Open = _ => true;
    private static readonly Func<int, bool?> Closed = _ => false;
    private static readonly Func<int, bool?> Unknown = _ => null;
    private static readonly Func<int, bool?> NeverAsked = n => throw new InvalidOperationException($"item #{n} looked up");

    private static readonly GoneEntry GoneNoChange = new("nochange", "NoChange|Cast|Spell Snare", 3899);
    private static readonly GoneEntry GoneSignature = new("signature", "ZoneIntegrity|Some Card|Exile+Graveyard", 3545);

    [Fact]
    public void ANewEntry_Fails()
    {
        var verdict = GateAllowListPolicy.Judge(
            ["nochange NoChange|Cast|Wild Nacatl", "signature Fault|X", "signature ZoneIntegrity|Y"], [], NeverAsked);

        verdict.Failures.Should().HaveCount(3).And.OnlyContain(f => f.StartsWith("NEW "));
        verdict.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void AGoneEntryWithAnOpenItem_Warns_ForBothLists()
    {
        var verdict = GateAllowListPolicy.Judge([], [GoneNoChange, GoneSignature], Open);

        verdict.Failures.Should().BeEmpty("an open defect reached by other seeds today does not fail the gate");
        verdict.Warnings.Should().HaveCount(2);
        verdict.Warnings.Should().Contain(w => w.Contains("Spell Snare") && w.Contains("#3899 is open"));
        verdict.Warnings.Should().Contain(w => w.Contains("Exile+Graveyard") && w.Contains("#3545 is open"));
    }

    [Fact]
    public void AGoneEntryWithAClosedItem_FailsTheDailyGateAsStale_NotAsANewFault()
    {
        var verdict = GateAllowListPolicy.Judge([], [GoneNoChange], Closed, itemStateFails: true);

        verdict.Failures.Should().ContainSingle().Which.Should()
            .StartWith("STALE ").And.Contain("#3899 is closed").And.Contain("not a new fault");
        verdict.Warnings.Should().BeEmpty();
    }

    /// <summary>27 December 2026: three issues were closed on the board and every pull request went red.</summary>
    [Fact]
    public void ClosingAnItemOnTheBoard_TurnsNoPullRequestRed()
    {
        var verdict = GateAllowListPolicy.Judge([], [GoneNoChange, GoneSignature], Closed,
            itemStateFails: GateAllowListPolicy.ItemStateFails("warn", inCi: true));

        verdict.Failures.Should().BeEmpty();
        verdict.Warnings.Should().HaveCount(2).And.OnlyContain(w => w.StartsWith("STALE ") && w.Contains("is closed"));
    }

    [Fact]
    public void AllTrackedEntriesUnreadable_WarnWithReasons()
    {
        var verdict = GateAllowListPolicy.Judge([], [GoneNoChange, GoneSignature], Unknown,
            whyUnread: _ => "HTTP 502 Bad Gateway");

        verdict.Failures.Should().BeEmpty();
        verdict.Warnings.Should().HaveCount(2).And.OnlyContain(w => w.StartsWith("UNREADABLE ") && w.Contains("HTTP 502"));
    }

    [Theory]
    [InlineData("signature Fault|X")]
    [InlineData("signature ZoneIntegrity|Y")]
    public void ANewGameFailureAndAnUnreadableItem_FailOnTheNewOne(string gameFailure)
    {
        var verdict = GateAllowListPolicy.Judge([gameFailure], [GoneNoChange], Unknown);

        verdict.Failures.Should().Equal($"NEW {gameFailure}");
        verdict.Warnings.Should().ContainSingle().Which.Should().StartWith("UNREADABLE ").And.Contain("#3899");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStaleEntryAndAnUnreadableItem_AreBothNamed_AndFailOnlyTheDailyGate(bool daily)
    {
        var verdict = GateAllowListPolicy.Judge([], [GoneNoChange, GoneSignature],
            issue => issue == GoneNoChange.Issue ? false : null, itemStateFails: daily);

        var (named, empty) = daily ? (verdict.Failures, verdict.Warnings) : (verdict.Warnings, verdict.Failures);
        named.Should().HaveCount(2).And.Contain(n => n.StartsWith("STALE ") && n.Contains("#3899"))
            .And.Contain(n => n.StartsWith("UNREADABLE ") && n.Contains("#3545"));
        empty.Should().BeEmpty();
    }

    [Fact]
    public void NewAndGoneTogether_FailOnTheNewOne_AndWarnOnTheGoneOne()
    {
        var verdict = GateAllowListPolicy.Judge(["nochange NoChange|Cast|Wild Nacatl"], [GoneNoChange], Open);

        verdict.Failures.Should().ContainSingle().Which.Should().Contain("Wild Nacatl");
        verdict.Warnings.Should().ContainSingle().Which.Should().Contain("Spell Snare");
    }

    [Fact]
    public void AllTrackedEntriesUnreadable_FailTheDailyGate_ButAnEntryWithNoItemStillWarns()
    {
        var legitimateNoOp = new GoneEntry("nochange", "NoChange|Cast|Pyroclasm", null);
        var verdict = GateAllowListPolicy.Judge([], [legitimateNoOp, GoneNoChange, GoneSignature], Unknown,
            itemStateFails: true, whyUnread: _ => "HTTP 502 Bad Gateway");

        verdict.Failures.Should().HaveCount(2).And.OnlyContain(f => f.StartsWith("UNREADABLE ") && f.Contains("HTTP 502"));
        verdict.Warnings.Should().ContainSingle().Which.Should().Contain("Pyroclasm").And.Contain("no item");
    }

    [Theory]
    [InlineData("warn", true, false)]   // the ci.yml gate step: the one way to be lenient in CI
    [InlineData("fail", true, true)]    // the daily gate says so itself
    [InlineData(null, true, true)]      // CI with no mode: strict
    [InlineData("", true, true)]
    [InlineData("Warn", true, true)]    // a misspelt value is not lenient
    [InlineData("1", true, true)]
    [InlineData("true", true, true)]
    [InlineData(null, false, false)]    // a local run, maybe offline, warns (#5060)
    [InlineData("warn", false, false)]
    [InlineData("fail", false, true)]
    public void TheModeIsStrictInCiUnlessItIsExactlyWarn(string? mode, bool inCi, bool fails) =>
        GateAllowListPolicy.ItemStateFails(mode, inCi).Should().Be(fails);

    /// <summary>GitHub, answering from a script: no test here uses the network.</summary>
    private sealed class FakeGitHub(Func<string, int, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        public List<(HttpMethod Method, string Body, string? AuthorizationScheme)> RequestsWithBody { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!.PathAndQuery);
            if (request.Content is { } content)
                RequestsWithBody.Add((request.Method, await content.ReadAsStringAsync(cancellationToken),
                    request.Headers.Authorization?.Scheme));
            return answer(request.RequestUri.PathAndQuery, Asked.Count);
        }
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static GitHubIssueState Reader(FakeGitHub github) => new(github, "owner/repo", token: null, attempts: 3, wait: _ => { });

    private static GitHubIssueState LegacyReader(FakeGitHub github, string? token = "fixture-token") =>
        new(github, LegacyGateIssues.Repository, token, attempts: 3, wait: _ => { });

    private static HttpResponseMessage GraphIssue(int issue, string state, string? id = null,
        string type = "Issue", string repository = LegacyGateIssues.Repository, bool errors = false, string? visibility = "PUBLIC")
    {
        var data = new
        {
            node = new
            {
                __typename = type,
                id = id ?? LegacyGateIssues.NodeIds[issue],
                number = issue,
                state,
                repository = visibility is null ? (object)new { nameWithOwner = repository } : new { nameWithOwner = repository, visibility },
            },
        };
        return errors ? Json(JsonSerializer.Serialize(new { data, errors = new[] { new { message = "private fixture detail" } } }))
            : Json(JsonSerializer.Serialize(new { data }));
    }

    private static void AssertAskedForNode((HttpMethod Method, string Body, string? AuthorizationScheme) request, int issue)
    {
        request.Method.Should().Be(HttpMethod.Post);
        request.AuthorizationScheme.Should().Be("Bearer");
        using var payload = JsonDocument.Parse(request.Body);
        payload.RootElement.GetProperty("query").GetString().Should().Contain("node(id: $id)")
            .And.Contain("repository { nameWithOwner visibility }");
        payload.RootElement.GetProperty("variables").GetProperty("id").GetString().Should().Be(LegacyGateIssues.NodeIds[issue]);
    }

    [Fact]
    public void AnItem_IsAskedForOnce()
    {
        var github = new FakeGitHub((_, _) => Json("{\"state\":\"closed\"}"));
        var states = Reader(github);

        states.IsOpen(7).Should().BeFalse();
        states.IsOpen(7).Should().BeFalse();

        github.Asked.Should().Equal("/repos/owner/repo/issues/7");
    }

    [Fact]
    public void ATransientFailure_IsRetried()
    {
        var github = new FakeGitHub((_, call) => call switch
        {
            1 => new HttpResponseMessage(HttpStatusCode.BadGateway),
            2 => throw new HttpRequestException("connection reset"),
            _ => Json("{\"state\":\"open\"}"),
        });

        Reader(github).IsOpen(7).Should().BeTrue();
        github.Asked.Should().HaveCount(3);
    }

    [Fact]
    public void ALastingFailure_IsUnknownWithItsReason_AndNothingMoreIsAsked()
    {
        var github = new FakeGitHub((_, _) => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var states = Reader(github);

        states.IsOpen(7).Should().BeNull();
        states.IsOpen(8).Should().BeNull();

        states.ProblemWith(8).Should().Contain("503");
        github.Asked.Should().HaveCount(3, "GitHub is unreachable: the second item is not tried");
    }

    [Fact]
    public void AMissingItem_IsNotRetried_AndDoesNotStopTheOthers()
    {
        var github = new FakeGitHub((path, _) => path.EndsWith("/7", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : Json("{\"state\":\"open\"}"));
        var states = Reader(github);

        states.IsOpen(7).Should().BeNull();
        states.IsOpen(8).Should().BeTrue();

        states.ProblemWith(7).Should().Contain("404");
        github.Asked.Should().HaveCount(2);
    }

    [Fact]
    public void TheOpenListing_AnswersForTheItemsOnIt_AndOnlyTheOthersAreAskedFor()
    {
        var firstPage = "[" + string.Join(",", Enumerable.Range(1, 100).Select(n => $"{{\"number\":{n}}}")) + "]";
        var github = new FakeGitHub((path, _) => path.EndsWith("&page=1", StringComparison.Ordinal) ? Json(firstPage)
            : path.EndsWith("&page=2", StringComparison.Ordinal) ? Json("[{\"number\":101}]")
            : Json("{\"state\":\"closed\"}"));
        var states = Reader(github);

        states.ReadOpenItems();

        states.IsOpen(1).Should().BeTrue();
        states.IsOpen(101).Should().BeTrue();
        states.IsOpen(200).Should().BeFalse();
        github.Asked.Should().HaveCount(3, "two pages, then the one item not listed");
    }


    [Fact]
    public void DisabledIssues_UseLiveLegacyStateForTheDailyGate()
    {
        var github = new FakeGitHub((_, call) => call switch
        {
            1 => new HttpResponseMessage(HttpStatusCode.Gone),
            2 => GraphIssue(3899, "OPEN"),
            3 => GraphIssue(3902, "CLOSED"),
            _ => Json("""{"data":{"node":null}}"""),
        });
        var states = LegacyReader(github);
        GoneEntry closed = new("nochange", "example", 3902);
        GoneEntry deleted = new("nochange", "other example", 4292);

        var verdict = GateAllowListPolicy.Judge([], [GoneNoChange, closed, deleted], states.IsOpen,
            itemStateFails: true, whyUnread: states.ProblemWith);

        verdict.Warnings.Should().ContainSingle().Which.Should().Contain("#3899 is open");
        verdict.Failures.Should().HaveCount(2).And.Contain(f => f.StartsWith("STALE ") && f.Contains("#3902"))
            .And.Contain(f => f.StartsWith("UNREADABLE ") && f.Contains("#4292"));
        states.IsOpen(3899).Should().BeTrue();
        states.IsOpen(4292).Should().BeNull();
        github.Asked.Should().Equal("/repos/Majik-Gaming/majik/issues/3899", "/graphql", "/graphql", "/graphql");
        AssertAskedForNode(github.RequestsWithBody[0], 3899);
        AssertAskedForNode(github.RequestsWithBody[1], 3902);
        AssertAskedForNode(github.RequestsWithBody[2], 4292);
    }

    [Fact]
    public void DisabledListing_OnlyReadsCitedKnownIssuesAndCachesTheirStates()
    {
        var github = new FakeGitHub((_, call) => call == 1 ? new HttpResponseMessage(HttpStatusCode.Gone)
            : GraphIssue(3941, "CLOSED", repository: "majik-gaming/Majik"));
        var states = LegacyReader(github);

        states.ReadOpenItems();
        states.IsOpen(3941).Should().BeFalse();
        states.IsOpen(3941).Should().BeFalse();
        states.IsOpen(7).Should().BeNull();
        states.ReadOpenItems();

        states.ProblemWith(7).Should().Contain("no legacy issue ID");
        github.Asked.Should().Equal("/repos/Majik-Gaming/majik/issues?state=open&per_page=100&page=1", "/graphql");
        AssertAskedForNode(github.RequestsWithBody.Should().ContainSingle().Which, 3941);
    }

    [Theory]
    [InlineData("wrong ID")]
    [InlineData("wrong number")]
    [InlineData("wrong type")]
    [InlineData("wrong repository")]
    [InlineData("private repository")]
    [InlineData("missing visibility")]
    [InlineData("wrong state")]
    [InlineData("partial data")]
    [InlineData("malformed data")]
    public void LegacyState_MustBeForTheExactIssueInACompleteResponse(string invalid)
    {
        const int issue = 3899;
        var github = new FakeGitHub((_, call) => call == 1 ? new HttpResponseMessage(HttpStatusCode.Gone) : invalid switch
        {
            "wrong ID" => GraphIssue(issue, "CLOSED", id: "I_wrong"),
            "wrong number" => GraphIssue(3902, "CLOSED", id: LegacyGateIssues.NodeIds[issue]),
            "wrong type" => GraphIssue(issue, "CLOSED", type: "PullRequest"),
            "wrong repository" => GraphIssue(issue, "CLOSED", repository: "other/repo"),
            "private repository" => GraphIssue(issue, "OPEN", visibility: "PRIVATE"),
            "missing visibility" => GraphIssue(issue, "OPEN", visibility: null),
            "wrong state" => GraphIssue(issue, "MERGED"),
            "partial data" => GraphIssue(issue, "CLOSED", errors: true),
            _ => Json("""{"data":{"node":[]}}"""),
        });
        var states = LegacyReader(github);

        states.IsOpen(issue).Should().BeNull();
        states.ProblemWith(issue).Should().NotBeNull().And.NotContain("private fixture detail");
        github.Asked.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("OPEN", "CLOSED")]
    [InlineData("CLOSED", "OPEN")]
    public async Task LegacyLookup_RejectsConflictingStateProperties(string first, string second)
    {
        const int issue = 3899;
        using var valid = GraphIssue(issue, second);
        var body = await valid.Content.ReadAsStringAsync();
        var ambiguous = body.Replace($"\"state\":\"{second}\"", $"\"state\":\"{first}\",\"state\":\"{second}\"");
        ambiguous.Should().NotBe(body);
        var github = new FakeGitHub((_, call) => call == 1 ? new HttpResponseMessage(HttpStatusCode.Gone) : Json(ambiguous));
        var states = LegacyReader(github);

        states.IsOpen(issue).Should().BeNull();
        states.ProblemWith(issue).Should().Be("GitHub returned invalid JSON");
    }

    [Theory]
    [InlineData("id", false)]
    [InlineData("id", true)]
    [InlineData("visibility", false)]
    [InlineData("visibility", true)]
    [InlineData("state", false)]
    [InlineData("state", true)]
    public async Task LegacyLookup_TreatsMalformedUnicodeAsUnreadable(string field, bool strict)
    {
        const int issue = 3899;
        using var valid = GraphIssue(issue, "OPEN");
        var body = await valid.Content.ReadAsStringAsync();
        var expected = field switch { "id" => LegacyGateIssues.NodeIds[issue], "visibility" => "PUBLIC", _ => "OPEN" };
        var malformed = body.Replace($"\"{field}\":{JsonSerializer.Serialize(expected)}", $"\"{field}\":\"\\uD800\"");
        malformed.Should().NotBe(body);
        var github = new FakeGitHub((_, call) => call == 1 ? new HttpResponseMessage(HttpStatusCode.Gone) : Json(malformed));
        var states = LegacyReader(github);

        var judgment = GateAllowListPolicy.Judge([], [GoneNoChange], states.IsOpen,
            itemStateFails: strict, whyUnread: states.ProblemWith);

        (strict ? judgment.Failures : judgment.Warnings).Should().ContainSingle().Which.Should().Contain("UNREADABLE");
        states.IsOpen(issue).Should().BeNull();
        states.ProblemWith(issue).Should().NotBeNull().And.NotContain("D800");
        github.Asked.Should().HaveCount(2);
    }

    [Fact]
    public void LegacyLookup_RequiresTheCanonicalRepositoryAndExistingAuthentication()
    {
        var github = new FakeGitHub((_, _) => new HttpResponseMessage(HttpStatusCode.Gone));

        new GitHubIssueState(github, "owner/repo", "fixture-token", 3, _ => { }).IsOpen(3899).Should().BeNull();
        LegacyReader(github, token: null).IsOpen(3899).Should().BeNull();

        github.Asked.Should().Equal("/repos/owner/repo/issues/3899", "/repos/Majik-Gaming/majik/issues/3899");
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public void OtherRestFailures_DoNotFallBackEvenForKnownIssues(HttpStatusCode failure)
    {
        var github = new FakeGitHub((_, _) => new HttpResponseMessage(failure));
        var states = LegacyReader(github);

        states.IsOpen(3899).Should().BeNull();
        states.ProblemWith(3899).Should().Contain($"HTTP {(int)failure}");
        github.Asked.Should().Equal("/repos/Majik-Gaming/majik/issues/3899");
    }

    [Fact]
    public void ATransientLegacyLookupFailure_RetriesTheSameAuthenticatedQuery()
    {
        var github = new FakeGitHub((_, call) => call switch
        {
            1 => new HttpResponseMessage(HttpStatusCode.Gone),
            2 => new HttpResponseMessage(HttpStatusCode.BadGateway),
            _ => GraphIssue(3899, "OPEN"),
        });

        LegacyReader(github).IsOpen(3899).Should().BeTrue();
        github.Asked.Should().Equal("/repos/Majik-Gaming/majik/issues/3899", "/graphql", "/graphql");
        AssertAskedForNode(github.RequestsWithBody[1], 3899);
        github.RequestsWithBody[0].Should().Be(github.RequestsWithBody[1]);
    }

    [Fact]
    public void AnAnswerWithAnUnrecognizedRestState_IsUnknown()
    {
        var github = new FakeGitHub((_, _) => Json("""{"state":"other"}"""));
        Reader(github).IsOpen(7).Should().BeNull();
    }

    [Fact]
    public void Warnings_AreWrittenToTheStepSummaryAndTheAnnotationsFile()
    {
        var dir = Directory.CreateTempSubdirectory("majik-gate-");
        try
        {
            var summary = Path.Combine(dir.FullName, "summary.md");
            var annotations = Path.Combine(dir.FullName, "warnings.txt");
            var warnings = GateAllowListPolicy.Judge([], [GoneNoChange], Unknown).Warnings;
            GateAllowListPolicy.Publish(warnings, summary, annotations);

            File.ReadAllText(summary).Should().Contain("Full-game gate").And.Contain("UNREADABLE").And.Contain("Spell Snare");
            File.ReadAllLines(annotations).Should().Equal(warnings);

            GateAllowListPolicy.Publish([], summary + ".none", annotations + ".none");
            File.Exists(summary + ".none").Should().BeFalse("no warnings, nothing written");
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void EveryGoneEntry_IsWrittenForTheRollingItem_AndAnEmptyFileWhenNoneIsGone()
    {
        var dir = Directory.CreateTempSubdirectory("majik-gate-");
        try
        {
            var gone = Path.Combine(dir.FullName, "gone.txt");
            GateAllowListPolicy.WriteGone([GoneSignature, GoneNoChange, new GoneEntry("nochange", "NoChange|Cast|Pyroclasm", null)], gone);
            File.ReadAllLines(gone).Should().Equal(
                "nochange | NoChange|Cast|Pyroclasm | no item",
                "nochange | NoChange|Cast|Spell Snare | #3899",
                "signature | ZoneIntegrity|Some Card|Exile+Graveyard | #3545");

            GateAllowListPolicy.WriteGone([], gone);
            File.Exists(gone).Should().BeTrue("an empty file distinguishes a clear report from a missing report");
            File.ReadAllText(gone).Should().BeEmpty();

            GateAllowListPolicy.WriteGone([GoneNoChange], null); // no path: nothing written, no error
        }
        finally { dir.Delete(recursive: true); }
    }
}
