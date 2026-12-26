using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"End the turn." (CR 725.1) as a spell, played through whole turns.</summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("when a bot casts the spells it keeps for an attack on it")]
public sealed class TimeStopInAGameTests
{
    private static readonly string[] Library = ["Forest", "Forest", "Forest", "Forest", "Forest"];

    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: Library);
        return seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
    }

    private static Card InHand(TestGame game, Player player, string name, string mana)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        return card;
    }

    private static List<StepStateType> Steps(TestGame game)
    {
        var seen = new List<StepStateType>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e => seen.Add(e.StepType));
        return seen;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task InResponseToASpell_TheSpellIsExiledAndTheTurnSkipsToCleanup(int seats)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var steps = Steps(game);
        Card? bolt = null, stop = null;
        game.Script(alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            bolt = InHand(game, alice, "Lightning Bolt", "R");
            game.Script(alice).QueueTargets([bob]);
            return new PriorityAction.CastSpell(bolt, []);
        });
        game.Script(bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            stop = InHand(game, bob, "Time Stop", "CCCCUU");
            return new PriorityAction.CastSpell(stop, []);
        });

        await game.RunTurnAsync(alice);

        bolt!.Zone.Should().Be(ZoneType.Exile);
        stop!.Zone.Should().Be(ZoneType.Exile, "it is exiled with the rest of the stack, not put into a graveyard");
        bob.LifeTotal.Should().Be(20);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        steps.Should().EndWith([StepStateType.PreCombatMain, StepStateType.Cleanup]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CounteredItEndsNothing(int seats)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var steps = Steps(game);
        Card? stop = null;
        game.Script(alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            stop = InHand(game, alice, "Time Stop", "CCCCUU");
            return new PriorityAction.CastSpell(stop, []);
        });
        game.Script(bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var counter = InHand(game, bob, "Counterspell", "UU");
            game.Script(bob).QueueTargets([game.Services.Stack.GetAll().Single()]);
            return new PriorityAction.CastSpell(counter, []);
        });

        await game.RunTurnAsync(alice);

        stop!.Zone.Should().Be(ZoneType.Graveyard);
        steps.Should().Contain(StepStateType.End);
    }

    [Theory]
    [InlineData(2, "heuristic")]
    [InlineData(2, "mcts")]
    [InlineData(4, "heuristic")]
    [InlineData(4, "mcts")]
    public async Task ABotHoldingItStopsAnAttack(int seats, string strategy)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        for (var i = 0; i < 6; i++) game.Place(bob, "Island");
        var stop = game.Place(bob, "Time Stop", ZoneType.Hand);
        var attacker = (Permanent)game.Place(alice, "Hill Giant");
        attacker.ResetTurnState();
        game.SetAgent(bob, Majik.Bot.BotSeat.Create(bob, "Burn", 1, strategy));
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, bob)]));
        var cast = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(alice);

        cast.Select(e => e.Spell.Card.Name).Should().Equal("Time Stop");
        bob.LifeTotal.Should().Be(20);
        stop.Zone.Should().Be(ZoneType.Exile);
    }

    // The spells a bot keeps for an attack: another player's is not one to spend them on.
    [Theory]
    [InlineData("Time Stop", "heuristic")]
    [InlineData("Time Stop", "mcts")]
    [InlineData("Merciful Mandate", "heuristic")]
    [InlineData("Fog", "heuristic")]
    public async Task ABotKeepsItWhenAnotherPlayerIsAttacked(string name, string strategy)
    {
        using var game = NewGame(4);
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Players[2]);
        foreach (var land in (string[])["Island", "Island", "Island", "Island", "Plains", "Forest"]) game.Place(bob, land);
        var held = game.Place(bob, name, ZoneType.Hand);
        var attacker = (Permanent)game.Place(alice, "Hill Giant");
        attacker.ResetTurnState();
        game.SetAgent(bob, Majik.Bot.BotSeat.Create(bob, "Burn", 1, strategy));
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, carol)]));

        await game.RunTurnAsync(alice);

        held.Zone.Should().Be(ZoneType.Hand);
        carol.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData(2, "Time Stop", "Time Stop")]
    [InlineData(4, "Time Stop", "Merciful Mandate")]
    [InlineData(2, "Fog", "Fog")]
    public async Task ABotStopsAnAttackWithOneSpell(int seats, string first, string second)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        for (var i = 0; i < 12; i++) game.Place(bob, i < 8 ? "Island" : i < 10 ? "Plains" : "Forest");
        game.Place(bob, first, ZoneType.Hand);
        game.Place(bob, second, ZoneType.Hand);
        var attacker = (Permanent)game.Place(alice, "Hill Giant");
        attacker.ResetTurnState();
        game.SetAgent(bob, Majik.Bot.BotSeat.Create(bob, "Burn", 1));
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, bob)]));
        var mostWaiting = 0;
        game.Services.EventBus.Subscribe<SpellCastEvent>(_ => mostWaiting = Math.Max(mostWaiting, game.Services.Stack.Count));

        await game.RunTurnAsync(alice);

        bob.LifeTotal.Should().Be(20);
        mostWaiting.Should().Be(1, "nothing is cast on top of the spell that stops the attack");
    }
}
