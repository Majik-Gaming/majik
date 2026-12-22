using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="StaticGrantFamily"/>: the reading as the family's definition on a creature of another name, with a
/// creature of the group on each side. The permanent you control has exactly the printed change, keywords and one quoted
/// trigger, which does what is printed for its controller; the other player's has none; and all of it ends with the source
/// (CR 611.3a, 613.1f). The quotes played are those of the pool lines that are read and fixtures with a change and a keyword.
/// </summary>
public sealed class StaticGrantProof : WholeLineProof<StaticGrantFamily>
{
    private const string Observed = "observed";

    private const string Draws = "Whenever this creature deals combat damage to a player, draw a card.";
    private const string Counters = "Whenever this creature deals combat damage to a player, put a +1/+1 counter on it.";

    // The pool prints no line with a change or a keyword before the quote yet.
    private static readonly LineReading Fixture = new(StaticGrantFamily.FamilyName,
        $"Creatures you control;+1/+1;flying;{Draws}");

    private sealed record Seen((int, int, string) Mine, int Triggers, (int, int, string) Theirs, int TheirTriggers, int Drawn,
        int Countered, int Exiled, int TriggersAfter);

    public override IEnumerable<LineReading> PoolReadings => [.. PrintedReadings, Fixture];

    public override string PartitionOf(LineReading node) => StaticGrantFamily.PartitionOf(node) ?? "";

    protected override CardEntity Host(LineReading node) => new() { Name = "Fixture Overseer", TypeLine = "Creature — Bird" };

    public override void Arrange(LineReading node, Scene scene)
    {
        for (var i = 0; i < 4; i++) scene.Game.Place(scene.You, "Forest", ZoneType.Library);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var definition = CardDefinition.Creature("Fixture Overseer", "{4}", 3, 5);
        if (!omitLine)
        {
            var abilities = Family.DefineOn(Host(node), node)
                ?? throw new NotSupportedException($"{node} has no definition form.");
            foreach (var ability in abilities) definition.WithAbility(ability);
        }
        var mine = (Permanent)game.Place(you, "Metallic Sliver");
        var theirs = (Permanent)game.Place(game.Bob, "Metallic Sliver");
        var card = (Permanent)game.Place(you, (Permanent)DefinitionBuild.Build(definition.Build(), you));
        using var scope = game.Game.EnterScope();
        game.CheckStateBasedActions();

        var seen = Read(mine);
        var theirsSeen = Read(theirs);
        var triggers = mine.Abilities.OfType<ITriggeredAbility>().Count();
        var theirTriggers = theirs.Abilities.OfType<ITriggeredAbility>().Count();
        var (hand, library, counters) = (you.Zones.Hand.Count, you.Zones.Library.Count, mine.Counters.Count(CounterType.PlusOnePlusOne));
        DamageFunnel.Deal(game.Bob, 1, mine, combat: true, events: game.Services.EventBus);
        await game.ResolveAsync();
        var (drawn, countered) = (you.Zones.Hand.Count - hand, mine.Counters.Count(CounterType.PlusOnePlusOne) - counters);
        var exiled = library - you.Zones.Library.Count - drawn;
        game.Leave(card, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        scene.Facts[Observed] = new Seen(seen, triggers, theirsSeen, theirTriggers, drawn, countered, exiled,
            mine.Abilities.OfType<ITriggeredAbility>().Count());
    }

    private static (int, int, string) Read(Permanent card)
    {
        var (power, toughness) = StaticBonusProof.Stats(card);
        return (power, toughness, string.Join(",", StaticBonusProof.Keywords(card)));
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var parts = StaticGrantFamily.Parse(node.Parameters)!;
        var seen = (Seen)scene.Facts[Observed]!;
        var (power, toughness) = parts.Change ?? (0, 0);
        var keywords = string.Join(",", parts.Keywords.Select(k => k.ToLowerInvariant()).Order(StringComparer.Ordinal));
        seen.Mine.Should().Be((1 + power, 1 + toughness, keywords), "your permanent of the group has the printed change (CR 613.4c)");
        seen.Theirs.Should().Be((1, 1, ""), "another player's permanent is not in the group (CR 109.5)");
        seen.Triggers.Should().Be(1, "it has the quoted trigger once (CR 613.1f)");
        seen.TheirTriggers.Should().Be(0);
        seen.TriggersAfter.Should().Be(0, "the grant ends with its source (CR 611.3a)");
        var quote = parts.Quote;
        (seen.Drawn, seen.Countered, seen.Exiled).Should().Be(
            (quote.Contains("draw a card", StringComparison.Ordinal) ? 1 : quote.Contains("draw two", StringComparison.Ordinal) ? 2 : 0,
                quote.Contains("+1/+1 counter", StringComparison.Ordinal) ? 1 : 0,
                quote.Contains("exile the top card", StringComparison.Ordinal) ? 1 : 0),
            "the quoted trigger does what is printed, once");
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var terms = node.Parameters.Split(';', 4);
        LineReading With(int at, string value) =>
            node with { Parameters = string.Join(';', terms.Select((t, i) => i == at ? value : t)) };
        yield return With(0, "Goblin creatures you control");
        yield return With(1, terms[1] == "+7/+7" ? "+6/+6" : "+7/+7");
        yield return With(2, terms[2].Contains("reach", StringComparison.Ordinal) ? "menace" : "reach");
        yield return With(3, terms[3] == Counters ? Draws : Counters);
    }
}
