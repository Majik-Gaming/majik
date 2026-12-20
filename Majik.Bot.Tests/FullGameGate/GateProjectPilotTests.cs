using System.Text;
using FluentAssertions;
using Xunit;

namespace Majik.Bot.Tests.FullGameGate;

[Trait("Category", "Guard")]
public sealed class GateProjectPilotTests
{
    private const string Manifest = """
        {"version":1,"aliases":[
            {"repo":"Majik-Gaming/majik","number":3606,"item":"PVTI_Alpha","draft":"DI_Alpha","row":"90071992547409933"},
            {"repo":"Majik-Gaming/majik","number":3661,"item":"PVTI_alpha","draft":"DI_alpha","row":"90071992547409934"},
            {"repo":"Majik-Gaming/majik","number":3902,"item":"PVTI_Gamma","draft":"DI_Gamma","row":"90071992547409935"}
        ]}
        """;

    private static Dictionary<string, string> HostedPilot() => new()
    {
        ["MAJIK_PROJECT_GATE_PILOT"] = "1",
        ["GITHUB_ACTIONS"] = "true",
        ["GITHUB_EVENT_NAME"] = "workflow_dispatch",
        ["GITHUB_REPOSITORY"] = "Majik-Gaming/majik",
        ["GITHUB_REF"] = "refs/heads/main",
    };

    [Fact]
    public void ARegularGateDoesNotInspectPilotInputs()
    {
        GitHubIssueState.ProjectPilotRequested(key => key == "MAJIK_PROJECT_GATE_PILOT"
            ? null : throw new InvalidOperationException("Regular gates do not read pilot inputs.")).Should().BeFalse();
    }

    [Fact]
    public void AManualMainDispatchCanOptIn()
    {
        var env = HostedPilot();
        GitHubIssueState.ProjectPilotRequested(key => env.GetValueOrDefault(key)).Should().BeTrue();
    }

    [Theory]
    [InlineData("GITHUB_ACTIONS", null)]
    [InlineData("GITHUB_EVENT_NAME", "pull_request")]
    [InlineData("GITHUB_EVENT_NAME", "merge_group")]
    [InlineData("GITHUB_EVENT_NAME", "schedule")]
    [InlineData("GITHUB_EVENT_NAME", "push")]
    [InlineData("GITHUB_REF", "refs/heads/experiment")]
    [InlineData("GITHUB_REF", "refs/tags/main")]
    [InlineData("GITHUB_REPOSITORY", "someone/majik")]
    [InlineData("MAJIK_PROJECT_GATE_PILOT", "true")]
    public void ARequestedPilotRefusesAnUntrustedContext(string key, string? value)
    {
        var env = HostedPilot();
        if (value is null) env.Remove(key);
        else env[key] = value;

        Action start = () => GitHubIssueState.ProjectPilotRequested(name => env.GetValueOrDefault(name));
        start.Should().Throw<InvalidOperationException>().WithMessage("*requires an explicit dispatch*");
    }

    [Theory]
    [InlineData(null, "fixture-legacy")]
    [InlineData("fixture-project", null)]
    [InlineData("fixture-secret", "fixture-secret")]
    [InlineData("invalid fixture-secret", "fixture-legacy")]
    [InlineData("fixture-secret", "invalid fixture-legacy")]
    [InlineData("fixture-secret", "ghs_fixture.header\r\nfixture")]
    public void MissingSharedOrMalformedCredentialsFailWithoutTheirValues(string? project, string? legacy)
    {
        Action start = () => GitHubIssueState.RequirePilotCredential(project, legacy);
        var exception = start.Should().Throw<InvalidOperationException>().Which;
        exception.Message.Should().Contain("requires").And.NotContain("fixture");
    }

    [Theory]
    [InlineData("ghs_fixture_opaque")]
    [InlineData("ghs_fixture-header.fixture-payload.fixture-signature")]
    public void BothActionsTokenFormatsKeepTheProjectCredentialSeparate(string legacy) =>
        GitHubIssueState.RequirePilotCredential("ghp_fixture_project", legacy).Should().Be("ghp_fixture_project");

    [Fact]
    public void TheReviewedIdentityManifestUsesExactCaseAndDecimalRows()
    {
        var aliases = Read(Manifest);
        aliases.Keys.Should().BeEquivalentTo([3606, 3661, 3902]);
        aliases[3606].Should().Be(new ProjectDraftIdentity("PVTI_Alpha", "DI_Alpha", 90_071_992_547_409_933));
        aliases[3661].Should().Be(new ProjectDraftIdentity("PVTI_alpha", "DI_alpha", 90_071_992_547_409_934));
    }

    [Fact]
    public void TheShippedManifestContainsOnlyTheThreeVerifiedProjectDrafts()
    {
        using var manifest = typeof(GitHubIssueState).Assembly.GetManifestResourceStream(
            "Majik.Bot.Tests.FullGameGate.project-gate-pilot-aliases.json");
        var aliases = GitHubIssueState.ReadPilotAliases(manifest);
        aliases.Should().BeEquivalentTo(new Dictionary<int, ProjectDraftIdentity>
        {
            [3606] = new("PVTI_lAHOABvwFM4BtmW6zhTJTQY", "DI_lAHOABvwFM4BtmW6zgMMfcE", 348736774),
            [3661] = new("PVTI_lAHOABvwFM4BtmW6zhTJTRs", "DI_lAHOABvwFM4BtmW6zgMMfcQ", 348736795),
            [3902] = new("PVTI_lAHOABvwFM4BtmW6zhTJTYQ", "DI_lAHOABvwFM4BtmW6zgMMfco", 348736900),
        });
    }

    [Fact]
    public void MissingAliasesFailClosed()
    {
        Action load = () => GitHubIssueState.ReadPilotAliases(null);
        load.Should().Throw<InvalidOperationException>().WithMessage("*aliases are missing or invalid*");
    }

    [Theory]
    [InlineData("\"version\":1", "\"version\":1,\"version\":1")]
    [InlineData("\"version\":1", "\"version\":2")]
    [InlineData("\"number\":3902", "\"number\":3903")]
    [InlineData("\"number\":3902", "\"number\":3661")]
    [InlineData("\"number\":3902", "\"number\":\"3902\"")]
    [InlineData("\"number\":3902", "\"number\":3902,\"title\":\"fixture-detail\"")]
    [InlineData("\"number\":3902", "\"number\":3902,\"number\":3902")]
    [InlineData("Majik-Gaming/majik", "Majik-Gaming/majik.project")]
    [InlineData("DI_Gamma", "DI_Alpha")]
    [InlineData("PVTI_Gamma", "PVTI_Alpha")]
    [InlineData("PVTI_Gamma", "I_Gamma")]
    [InlineData("DI_Gamma", "\\uD800")]
    [InlineData("90071992547409935", "090071992547409935")]
    [InlineData("90071992547409935", "90071992547409933")]
    [InlineData("90071992547409935", "9223372036854775808")]
    [InlineData("\"90071992547409935\"", "90071992547409935")]
    public void UnreviewedMalformedOrDuplicateAliasesFailWithoutExposingTheInput(string original, string replacement)
    {
        Action load = () => Read(Manifest.Replace(original, replacement, StringComparison.Ordinal));
        var exception = load.Should().Throw<InvalidOperationException>().Which;
        exception.Message.Should().Contain("aliases are missing or invalid").And.NotContain("fixture-detail");
    }

    private static IReadOnlyDictionary<int, ProjectDraftIdentity> Read(string value)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(value));
        return GitHubIssueState.ReadPilotAliases(stream);
    }
}
