using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5000 — the family of the printed line that is wholly "Infect" on a
/// creature card (CR 702.90). Every card with a definition that prints the
/// line is played in real games. Attacking unblocked, its combat damage
/// gives the defending player that many poison counters and takes no life
/// (CR 702.90b, 120.3b): that is what tells it from wither, whose damage to
/// a player is loss of life. In combat with a creature, its damage is that
/// many -1/-1 counters on the creature and no damage is marked (CR 702.90c,
/// 120.3d). A creature without infect in the same two combats takes life
/// and marks damage. The mechanism is proved once
/// (<c>KeywordEnforcement.Combat</c>, Glistener Elf); the citation is
/// <c>family:infect(this)</c>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("infect")]
public sealed partial class InfectLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new InfectLinesInAGameTests().EveryInfectLine_DealsItsDamageAsPoisonCountersAndAsMinusCounters(name));

    /// <summary>Cards whose line does not hold yet in these games, sorted by
    /// name, each value starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("infect");

    public static TheoryData<string> Cards() => Family.Cards();

    /// <summary>The creature without infect that the same combats are played
    /// with: it takes life and marks damage.</summary>
    private const string Without = "Grizzly Bears";

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryInfectLine_DealsItsDamageAsPoisonCountersAndAsMinusCounters(string name)
    {
        Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once");
        var canBeBlocked = !(EmbeddedCardRepository.Shared.GetByName(name)!.OracleText ?? "").Contains("can't be blocked", StringComparison.Ordinal);

        // Chained Throatseeker may attack only a poisoned player (CR 508.1c): the defending player starts with a counter
        // in its games.
        var before = name == "Chained Throatseeker" ? 1 : 0;

        // To a player: poison counters, and no loss of life (CR 702.90b).
        foreach (var attacker in new[] { name, Without })
        {
            using var game = NewGame();
            var card = (Permanent)game.Place(game.Alice, attacker);
            Poison(game, before);
            PrepareCombat(game, card);
            var fought = await KeywordLines.Fight(game, game.Alice, [card]);
            var dealt = fought.DealtBy(card, game.Bob);
            dealt.Should().BePositive($"{attacker} attacks unblocked and deals combat damage");
            if (attacker == name)
            {
                game.Bob.PoisonCounters.Should().Be(before + dealt, $"{name} has infect: its damage to a player is that many poison counters (CR 702.90b)");
                game.Bob.LifeTotal.Should().Be(20, "damage from a source with infect causes no loss of life (CR 120.3b)");
            }
            else
            {
                game.Bob.PoisonCounters.Should().Be(before);
                game.Bob.LifeTotal.Should().Be(20 - dealt, $"{Without} has no infect: its damage is loss of life (CR 120.3a)");
            }
            game.Alice.PoisonCounters.Should().Be(0);
        }

        // To a creature: -1/-1 counters, and no marked damage (CR 702.90c). The
        // creature it fights has toughness 6, so it is on the battlefield afterwards.
        foreach (var fighter in new[] { name, Without })
        {
            using var game = NewGame();
            var card = (Permanent)game.Place(game.Alice, fighter);
            Poison(game, before);
            PrepareCombat(game, card);
            Permanent other;
            KeywordLines.Fought fought;
            int marked = 0;
            if (canBeBlocked)
            {
                other = (Permanent)game.Place(game.Bob, "Hover Barrier");
                game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.CombatDamageDealtEvent>(_ => marked = Math.Max(marked, other.MarkedDamage));
                fought = await KeywordLines.Fight(game, game.Alice, [card], (other, card));
                fought.Blocked(other, card).Should().BeTrue($"Hover Barrier blocks {fighter}");
            }
            else
            {
                // It can't be blocked: it blocks.
                other = (Permanent)game.Place(game.Bob, "Scaled Wurm");
                game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.CombatDamageDealtEvent>(_ => marked = Math.Max(marked, other.MarkedDamage));
                fought = await KeywordLines.Fight(game, game.Bob, [other], (card, other));
                fought.Blocked(card, other).Should().BeTrue($"{fighter} blocks Scaled Wurm");
            }
            var dealt = fought.DealtBy(card, other);
            dealt.Should().BePositive($"{fighter} deals combat damage to {other.Name}");
            other.Zone.Should().Be(ZoneType.Battlefield);
            if (fighter == name)
            {
                other.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(dealt,
                    $"{name} has infect: its damage to a creature is that many -1/-1 counters (CR 702.90c)");
                marked.Should().Be(0, "damage from a source with infect is not marked on the creature (CR 120.3d)");
            }
            else
            {
                other.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
                marked.Should().Be(dealt, $"{Without} has no infect: its damage is marked on the creature (CR 120.3e)");
            }
            (game.Alice.PoisonCounters, game.Bob.PoisonCounters).Should().Be((0, before));
        }

        if (ProliferatePrice().Match(EmbeddedCardRepository.Shared.GetByName(name)!.OracleText ?? "") is { Success: true } price)
            foreach (var client in new[] { false, true })
                await ProliferatesItsOwnInfectDamage(name, price.Groups["mana"].Value, client);
    }

    private static void PrepareCombat(TestGame game, Permanent fighter)
    {
        // Ogre Menial starts with zero power. Pay for its printed pump before combat damage.
        if (fighter.Name != "Ogre Menial") return;
        var mountain = (Permanent)game.Place(game.Alice, "Mountain");
        var mana = mountain.Abilities.OfType<ManaAbility>().Single();
        var pump = fighter.Abilities.OfType<ActivatedAbility>().Single();
        var script = game.Script(game.Alice);
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ => new PriorityAction.ActivateManaAbility(mountain, mana));
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ => new PriorityAction.ActivateAbility(pump, []));
    }

    // CR 707.2, 613.1f and 613.7. The printed marker is copied and can be removed.
    // An independent grant can give the same ability back after the removal.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ACopyKeepsPrintedInfectUntilItLosesItsAbilities(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var original = (Permanent)game.Place(game.Bob, "Glistener Elf");
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones));
        game.Leave(original, ZoneType.Exile);

        DamageFunnel.Deal(game.Bob, 1, copy);
        (game.Bob.PoisonCounters, game.Bob.LifeTotal).Should().Be((1, 20));

        game.Services.Effects.Register(AbilityEffects.LoseAll(copy));
        DamageFunnel.Deal(game.Bob, 1, copy);
        (game.Bob.PoisonCounters, game.Bob.LifeTotal).Should().Be((1, 19));

        game.Services.Effects.Register(AbilityEffects.Grant(copy, "Infect"));
        DamageFunnel.Deal(game.Bob, 1, copy);
        (game.Bob.PoisonCounters, game.Bob.LifeTotal).Should().Be((2, 19));
    }

    private static void Poison(TestGame game, int counters)
    {
        if (counters == 0) return;
        using var scope = game.Game.EnterScope();
        game.Bob.AddPoisonCounters(counters, byEffect: false);
    }

    private static TestGame NewGame() => NodePilot.Table.New(deck: KeywordLines.Library);
}
