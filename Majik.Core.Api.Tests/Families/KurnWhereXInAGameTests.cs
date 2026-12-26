using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.WholeCards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Kurn, Son of Mogh: draw X cards and lose X life, X the opponents attacked this turn (CR 508.6), one value fixed
/// as the instructions are applied (CR 608.2h). The bot games cover each card the slice made playable.</summary>
[OwnCardRows("a bot casts and plays each card the slice made playable")]
public sealed class KurnWhereXInAGameTests
{
    private const string Kurn = "Kurn, Son of Mogh";

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        return new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null);
    }

    private static Creature Put(TestGame table, Player player, string name = "Grizzly Bears")
    {
        var creature = (Creature)table.Place(player, name);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static void Declare(TestGame table, Player attacker, params (Permanent Creature, object Defender)[] attacks) =>
        table.Script(attacker).QueueAttackers(
            new CombatPlan([.. attacks.Select(a => new AttackerDeclaration(a.Creature, a.Defender))]));

    // The hand and life of the attacker as the turn's combat starts and after the ability has resolved.
    private static async Task<(int Drawn, int Lost)> Attack(TestGame table, Player you)
    {
        var (hand, life) = (0, 0);
        table.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            (hand, life) = (you.Zones.Hand.GetCards().Count(), you.LifeTotal);
            return PriorityAction.Pass;
        });
        var after = (Hand: 0, Life: 0);
        table.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            after = (you.Zones.Hand.GetCards().Count(), you.LifeTotal);
            return PriorityAction.Pass;
        });
        await table.PlayOnAsync(you, turn: 2, lastTurn: 2);
        return (after.Hand - hand, life - after.Life);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    public async Task OneOpponentAttackedIsOneCardAndOneLife(int seats, int expected)
    {
        using var table = Table(seats);
        var you = table.Alice;
        var kurn = Put(table, you, Kurn);
        Declare(table, you, (kurn, table.Bob));

        var result = await Attack(table, you);

        result.Should().Be((expected, expected));
    }

    [Fact] // CR 508.6 — distinct players, not attackers: two at Bob and one at Carol is two.
    public async Task CountsDistinctPlayersIncludingThoseOtherCreaturesAttack()
    {
        using var table = Table(4);
        var you = table.Alice;
        var kurn = Put(table, you, Kurn);
        var (first, second) = (Put(table, you), Put(table, you));
        Declare(table, you, (kurn, table.Bob), (first, table.Bob), (second, table.Carol));

        var result = await Attack(table, you);

        result.Should().Be((2, 2));
    }

    [Fact] // CR 614.6, 608.2h — a draw that does not happen does not lower the life lost.
    public async Task ADrawThatIsNotAllowedDoesNotLowerTheLifeLost()
    {
        using var table = Table(4);
        var you = table.Alice;
        var kurn = Put(table, you, Kurn);
        var second = Put(table, you);
        table.Place(table.Bob, "Spirit of the Labyrinth");
        Declare(table, you, (kurn, table.Bob), (second, table.Carol));
        // One card a turn: the second of the two draws does not happen.
        var result = await Attack(table, you);

        result.Should().Be((1, 2));
    }

    [Theory] // CR 113.7a — the trigger resolves and counts though Kurn has died.
    [InlineData(2)]
    [InlineData(4)]
    public async Task KurnDyingBeforeItResolvesStillDrawsAndLoses(int seats)
    {
        using var table = Table(seats);
        var (you, foe) = (table.Alice, table.Bob);
        var kurn = Put(table, you, Kurn);
        var bolt = table.Place(foe, "Lightning Bolt", ZoneType.Hand);
        table.Place(foe, "Mountain");
        Declare(table, you, (kurn, foe));
        table.Script(foe).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            table.Script(foe).QueueTargets([kurn]);
            return new PriorityAction.CastSpell((Card)bolt, []);
        });

        var result = await Attack(table, you);

        kurn.Zone.Should().Be(ZoneType.Graveyard);
        result.Should().Be((1, 1));
    }

    public static TheoryData<string, int> BotCards()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in new[] { Kurn, "Champion of Dusk", "Graveborn Muse", "Northern Air Temple" })
        foreach (var seats in new[] { 2, 4 })
            data.Add(card, seats);
        return data;
    }

    // Each newly playable card, cast and used by bots at every seat.
    [Theory]
    [MemberData(nameof(BotCards))]
    public async Task BotsCastAndPlayTheCard(string name, int seats)
    {
        using var table = Table(seats);
        var you = table.Alice;
        var card = (Card)table.Place(you, name, ZoneType.Hand);
        for (var i = 0; i < 6; i++) table.Place(you, "Swamp");
        foreach (var seat in table.Players) table.SetAgent(seat, new HeuristicBotAgent());

        await table.PlayOnAsync(you, turn: 2, lastTurn: 2 + seats + 1);

        card.Zone.Should().NotBe(ZoneType.Hand, "the bot casts it");
    }
}
