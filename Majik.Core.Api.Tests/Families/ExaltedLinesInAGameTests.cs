using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5963 — the family of printed lines that are exalted alone on a permanent card (CR 702.83a: "Whenever a creature you control
/// attacks alone, that creature gets +1/+1 until end of turn"). Every card that prints the line is on the battlefield while a
/// vanilla creature attacks alone in a real turn: it triggers once for each printed instance, the bonus arrives as the triggers
/// resolve and ends in cleanup (CR 514.2), and two attackers, or another player's lone attacker, trigger nothing (CR 506.5,
/// 603.3a). The cards that print it are read by name, the ones another line keeps refused included.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(ExaltedKeywordFamily))]
[PlaysFamily("exalted")]
public sealed class ExaltedLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.Plain));

    private const string Attacker = "Memnite";

    /// <summary>Cards whose line does not hold yet in these games, sorted by
    /// name, each value starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("exalted");

    /// <summary>Every card of the pool that prints the line, claimed or refused for another line.</summary>
    public static TheoryData<string> Printing()
    {
        var data = new TheoryData<string>();
        foreach (var name in PrintingCards()) data.Add(name);
        return data;
    }

    internal static IReadOnlyList<string> PrintingCards() =>
        [.. FamilyCards.PoolLines()
            .Where(c => c.Lines.Any(l => Family.Reads(c.Card, l.RecordText)))
            .Select(c => c.Card.Name).Distinct().Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Printing))]
    public Task EveryExaltedLine_PumpsTheLoneAttackerOnceForEachInstance(string name) => Plays(name, Variant.Plain);

    /// <summary>The card's three games under a generated scenario: a lone attacker, two attackers, a lone attacker of the other side.</summary>
    internal static async Task Plays(string name, Variant variant)
    {
        await AttacksAlone(name, variant);
        await AttacksTogether(name, variant);
        await AnotherPlayersCreatureAttacksAlone(name, variant);
    }

    /// <summary>The instances the card prints (CR 113.2c).</summary>
    private static int InstancesOf(string name)
    {
        var (card, lines) = FamilyCards.PoolLines().Single(c => c.Card.Name == name);
        return lines.Select(l => Family.ParametersOf(card, l.RecordText))
            .OfType<string>().Sum(p => int.Parse(p, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static async Task AttacksAlone(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var (you, foe) = (table.You, table.Foe);
        game.Services.Triggers.AddAbilitySuppression(game, ability => ability is TriggeredAbility
            { Definition.When: Majik.Core.Definitions.TriggerDef.AttacksAlone });
        var card = table.Put(name);
        var attacker = (Creature)game.Place(you, Attacker);
        var instances = InstancesOf(name);
        var fired = Firings(game, out var all);
        var life = foe.LifeTotal;
        (int, int)? waiting = null;
        (int, int)? resolved = null;
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, foe)]));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            waiting = (attacker.Power, attacker.Toughness);
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            resolved = (attacker.Power, attacker.Toughness);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        fired(card).Should().Be(instances, $"{name} triggers once for each instance (CR 113.2c, 603.2)");
        waiting.Should().Be((1, 1), "nothing changes before a trigger resolves (CR 603.3)");
        resolved.Should().Be((1 + all(), 1 + all()), "each instance gives +1/+1 (CR 702.83a)");
        // A refused card's other line may change the combat beside exalted (double strike on a lone attacker).
        if (Family.PlayedCards().Contains(name))
            (life - foe.LifeTotal).Should().Be(1 + all(), "the pumped creature dealt the combat damage");
        (attacker.Power, attacker.Toughness).Should().Be((1, 1), "the bonus ends in cleanup (CR 514.2)");
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static async Task AttacksTogether(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var (you, foe) = (table.You, table.Foe);
        var card = table.Put(name);
        var first = (Creature)game.Place(you, Attacker);
        var second = (Creature)game.Place(you, "Grizzly Bears");
        var fired = Firings(game, out var all);
        game.Script(you).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(first, foe), new AttackerDeclaration(second, foe)]));

        await game.RunTurnAsync(you);

        fired(card).Should().Be(0, $"{name} does not trigger when two creatures attack (CR 506.5)");
        all().Should().Be(0);
    }

    // CR 603.3a — "a creature you control": another player's lone attacker is not yours.
    private static async Task AnotherPlayersCreatureAttacksAlone(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var (you, foe) = (table.You, table.Foe);
        var card = table.Put(name);
        var attacker = (Creature)game.Place(foe, Attacker);
        var fired = Firings(game, out var all);
        game.SetTurn(foe);
        game.Script(foe).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, you)]));

        await game.RunTurnAsync(foe);

        fired(card).Should().Be(0, $"{name} watches only its controller's creatures (CR 702.83a)");
        all().Should().Be(0);
        (attacker.Power, attacker.Toughness).Should().Be((1, 1));
    }

    /// <summary>The exalted triggers as they trigger: those of one source, and, through <paramref name="all"/>, every one.</summary>
    private static Func<ICard, int> Firings(TestGame game, out Func<int> all)
    {
        var fired = new List<TriggeredAbility>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Exalted" } trigger) fired.Add(trigger);
        });
        all = () => fired.Count;
        return source => fired.Count(t => ReferenceEquals(t.Source, source));
    }
}
