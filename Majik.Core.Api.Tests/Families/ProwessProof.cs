using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using static Majik.Core.Api.Tests.Families.CombatKeywordLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Every printed list on a definition-built 2/2 with all its keywords: a noncreature spell is cast and each prowess instance
/// is seen as its own trigger (CR 702.108b), and the keywords beside it play the per-card combat games of their own.
/// The reader covers one-face creatures with prowess beside flying, haste, menace or vigilance. The single and multiple
/// partitions preserve every printed instance. The per-card games run a whole turn through cleanup.
/// </summary>
public sealed class ProwessProof : WholeLineProof<ProwessKeywordFamily>
{
    private const string HostName = "Prowess Creature";
    private const string CaseKey = "prowess games";
    private static readonly CardEntity Creature = new() { Name = HostName, TypeLine = "Creature" };

    private sealed record ProwessCase(LineReading Reading, CardDefinition Definition)
    {
        public List<Action> Checks { get; } = [];
    }

    public override string PartitionOf(LineReading node) =>
        InstancesOf(node) == 1 ? ProwessKeywordFamily.Single : ProwessKeywordFamily.Multiple;

    protected override CardEntity Host(LineReading node) => Creature;

    public override void Arrange(LineReading node, Scene scene) =>
        scene.Facts.Add(CaseKey, new ProwessCase(node, DefinitionOf(node)));

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var games = (ProwessCase)scene.Facts[CaseKey]!;
        var definition = omitLine ? CardDefinition.Creature(HostName, "{0}", 2, 2).Build()
            : node == games.Reading ? games.Definition : DefinitionOf(node);
        await CastsANoncreatureSpell(scene, definition, InstancesOf(games.Reading), games.Checks);

        // The mutant gets the original's combat declarations, opponents and checks.
        var expected = KeywordsOf(games.Reading);
        var removedFlying = expected.Contains("flying") && (omitLine || !KeywordsOf(node).Contains("flying"));
        var subject = new CombatSubject(HostName, Variant.Plain, expected.Contains, true, definition, games.Checks, removedFlying);
        foreach (var keyword in expected.Where(ProwessKeywordFamily.Companions.Contains)) await Plays(subject, keyword);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var games = (ProwessCase)scene.Facts[CaseKey]!;
        games.Checks.Should().NotBeEmpty();
        foreach (var check in games.Checks) check();
        ScenarioKit.Unchanged(before, after, 1);
    }

    // CR 702.108a, 603.3 — one trigger above the spell for each instance, and nothing changes until it resolves.
    private static async Task CastsANoncreatureSpell(Scene scene, CardDefinition definition, int instances, List<Action> checks)
    {
        var game = scene.Game;
        var you = scene.You;
        var host = game.Place(you, (Creature)DefinitionBuild.Build(definition, you));
        var bauble = game.Place(you, "Mishra's Bauble", ZoneType.Hand);
        game.SetTurn(you);

        var cast = await game.CastAsync(you, bauble);
        var firings = OnStack(game, host);
        var waiting = (host.Power, host.Toughness);
        await game.ResolveAsync();
        var resolved = (host.Power, host.Toughness);

        checks.Add(() =>
        {
            cast.Should().BeTrue();
            firings.Should().Be(instances, "each instance of prowess triggers separately (CR 702.108b)");
            waiting.Should().Be((2, 2), "nothing changes before a trigger resolves (CR 603.3)");
            resolved.Should().Be((2 + instances, 2 + instances), "each instance gives +1/+1 (CR 702.108a)");
        });
    }

    /// <summary>The prowess triggers of <paramref name="source"/> on the stack once a player would get priority.</summary>
    internal static int OnStack(TestGame game, ICard source)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        return game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Count(t => t.KeywordName == "Prowess" && ReferenceEquals(t.Source, source));
    }

    private static string[] KeywordsOf(LineReading node) => node.Parameters.Split(';');

    private static int InstancesOf(LineReading node) => KeywordsOf(node).Count(k => k == "prowess");

    private CardDefinition DefinitionOf(LineReading node)
    {
        var builder = CardDefinition.Creature(HostName, "{0}", 2, 2);
        foreach (var ability in Family.Define(node)!.Value) builder.WithAbility(ability);
        return builder.Build();
    }

    /// <summary>One prowess more; each keyword left out; each companion changed for one the games can tell apart.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var keywords = KeywordsOf(node);
        yield return node with { Parameters = node.Parameters + ";prowess" };
        for (var i = 0; i < keywords.Length; i++)
        {
            yield return node with { Parameters = string.Join(";", keywords.Where((_, j) => j != i)) };
            if (keywords[i] == "prowess") continue;
            var replacement = ReplacementFor(keywords[i]);
            yield return node with { Parameters = string.Join(";", keywords.Select((k, j) => j == i ? replacement : k)) };
        }
    }

    private static string ReplacementFor(string keyword) => keyword switch
    {
        "flying" => "haste",
        "menace" => "vigilance",
        "haste" => "vigilance",
        "vigilance" => "haste",
        _ => throw new ArgumentOutOfRangeException(nameof(keyword), keyword, "Unknown companion keyword"),
    };
}
