using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using static Majik.Core.Api.Tests.Families.CombatKeywordLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every printed list runs the per-card combat games on a definition-built 2/2 with all its keywords.</summary>
public sealed class CombatKeywordProof : WholeLineProof<CombatKeywordFamily>
{
    private const string HostName = "Combat Keyword Creature";
    private const string CaseKey = "combat keyword games";
    private static readonly CardEntity Creature = new() { Name = HostName, TypeLine = "Creature" };

    private sealed record CombatCase(LineReading Reading, CardDefinition Definition)
    {
        public List<Action> Checks { get; } = [];
        public string? PlayedSeparator { get; set; }
    }

    // A list is filed under the keyword the family reads with no list of its own to prove it, when it has one.
    public override string PartitionOf(LineReading node) =>
        KeywordsOf(node).FirstOrDefault(k => k is "indestructible" or "hexproof" or "battle cry") ?? KeywordsOf(node)[0];

    protected override CardEntity Host(LineReading node) => Creature;

    public override void Arrange(LineReading node, Scene scene) =>
        scene.Facts.Add(CaseKey, new CombatCase(node, DefinitionOf(node)));

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var games = (CombatCase)scene.Facts[CaseKey]!;
        games.PlayedSeparator = node.Rest;
        var expected = KeywordsOf(games.Reading);
        var definition = omitLine ? CardDefinition.Creature(HostName, "{0}", 2, 2).Build()
            : node == games.Reading ? games.Definition : DefinitionOf(node);
        // The mutant gets the original's combat declarations, opponents and checks.
        var subject = new CombatSubject(HostName, Variant.Plain, expected.Contains, true, definition, games.Checks);
        foreach (var keyword in expected) await Plays(subject, keyword);

        if (expected.Contains("deathtouch") || expected.Contains("lifelink")) await NoncombatDamage(subject);
        if (expected.Contains("trample")) await TrampleOverMarkedDamage(subject);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var games = (CombatCase)scene.Facts[CaseKey]!;
        games.PlayedSeparator.Should().Be(node.Rest, "the reading keeps its printed separator");
        games.Checks.Should().NotBeEmpty();
        foreach (var check in games.Checks) check();
    }

    // CR 701.14, 702.2b, 702.15b — the effects of these keywords also apply to noncombat damage.
    private static async Task NoncombatDamage(CombatSubject subject)
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        var card = subject.Put(game);
        var giant = Other(game, game.Bob, "Hill Giant");
        var spell = game.Place(game.Alice, "Prey Upon", ZoneType.Hand);
        game.Place(game.Alice, "Forest");
        var life = game.Alice.LifeTotal;
        var cast = await game.CastAsync(game.Alice, spell, card, giant);
        await game.ResolveAsync();

        subject.Check(game, () =>
        {
            cast.Should().BeTrue();
            card.Zone.Should().Be(subject.Prints("indestructible") ? ZoneType.Battlefield : ZoneType.Graveyard,
                "the 3/3 dealt lethal damage back in the fight (CR 701.14a, 702.12b)");
            if (subject.Prints("deathtouch"))
                giant.Zone.Should().Be(ZoneType.Graveyard, "deathtouch destroys the 3/3 dealt 2 noncombat damage (CR 702.2b)");
            if (subject.Prints("lifelink"))
                game.Alice.LifeTotal.Should().Be(life + 2, "lifelink gains life for the 2 noncombat damage (CR 702.15b)");
        });
    }

    // CR 702.19b — damage already marked counts toward lethal before assigning the excess to the player.
    private static async Task TrampleOverMarkedDamage(CombatSubject subject)
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        var card = subject.Put(game);
        var blockerName = subject.Prints("flying") ? "Storm Crow" : "Grizzly Bears";
        var blockers = Enumerable.Range(0, subject.Prints("menace") ? 2 : 1)
            .Select(_ => Other(game, game.Bob, blockerName)).ToList();
        foreach (var blocker in blockers)
        {
            game.Place(game.Alice, "Mountain");
            var dart = game.Place(game.Alice, "Lava Dart", ZoneType.Hand);
            (await game.CastAsync(game.Alice, dart, blocker)).Should().BeTrue("Lava Dart marks the blocker before combat");
            await game.ResolveAsync();
        }

        Strengthen(game, card, atLeast: blockers.Count + 1);
        var life = game.Record<LifeChangedEvent>();
        var fought = await Fight(game, game.Alice, [card], blockers.Select(b => (b, card)).ToArray());
        subject.AcknowledgeBlockAgainstAddedFlying(fought, game.Bob, blockerName);

        subject.Check(game, () =>
        {
            fought.Refused.Should().BeEmpty();
            foreach (var blocker in blockers)
            {
                fought.Blocked(blocker, card).Should().BeTrue();
                fought.DealtBy(card, blocker).Should().Be(1, "a 2-toughness blocker already has 1 damage marked (CR 702.19b)");
                blocker.Zone.Should().Be(ZoneType.Graveyard);
            }
            fought.DealtBy(card, game.Bob).Should().BePositive("trample deals the excess to the defending player (CR 702.19b)");

            if (subject.Prints("lifelink"))
            {
                // CR 702.15b, 510.2 — each simultaneous batch from one source gains life in one event.
                var damageByStep = fought.Damage.Where(d => ReferenceEquals(d.Source, card))
                    .GroupBy(d => d.IsFirstStrike).Select(step => step.Sum(d => d.Amount));
                life.Where(e => e.Player == game.Alice).Select(e => e.NewLife - e.PreviousLife)
                    .Should().Equal(damageByStep, "damage to the blocker and player gains its combined amount at once");
            }
        });
    }

    private static string[] KeywordsOf(LineReading node) => node.Parameters.Split(';');

    private static CardDefinition DefinitionOf(LineReading node)
    {
        var builder = CardDefinition.Creature(HostName, "{0}", 2, 2);
        foreach (var keyword in KeywordsOf(node))
            builder.WithKeyword(KeywordNames.All.Single(k => k.Equals(keyword, StringComparison.OrdinalIgnoreCase)));
        return builder.Build();
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var keywords = KeywordsOf(node);
        for (var i = 0; i < keywords.Length; i++)
        {
            if (keywords.Length > 1)
                yield return node with { Parameters = string.Join(";", keywords.Where((_, j) => j != i)) };

            var replacement = ReplacementFor(keywords[i]);
            yield return node with { Parameters = string.Join(";", keywords.Select((k, j) => j == i ? replacement : k)) };
        }
    }

    private static string ReplacementFor(string keyword) => keyword switch
    {
        "flying" => "reach",
        "reach" => "flying",
        "vigilance" => "haste",
        "haste" => "vigilance",
        "lifelink" => "deathtouch",
        "deathtouch" => "lifelink",
        "trample" => "first strike",
        "first strike" => "trample",
        "double strike" => "first strike",
        "menace" => "flying",
        "defender" => "vigilance",
        "indestructible" => "hexproof",
        "hexproof" => "indestructible",
        "battle cry" or "shadow" or "horsemanship" or "skulk" or "flanking" => "vigilance",
        _ => throw new ArgumentOutOfRangeException(nameof(keyword), keyword, "Unknown combat keyword"),
    };
}
