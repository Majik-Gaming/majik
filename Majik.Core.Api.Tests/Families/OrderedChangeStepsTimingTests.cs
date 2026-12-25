using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Joined steps that change a creature, when the target, control, the players or the table change (CR 115.6,
/// 514.2, 608.2b, 611.2c, 704.3, 800.4a).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("a target gone, no target chosen, a change of control, a late creature, a lethal shrink, a copy, a concession and a fork")]
public sealed class OrderedChangeStepsTimingTests
{
    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", 10)]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static async Task<Card> Cast(TestGame game, string name, params object[] targets)
    {
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "BBBBBBWWWWWUUUUURRRRGGGG");
        if (targets.Length > 0) game.Script(game.Alice).QueueTargets(targets);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue($"{name} is cast");
        return card;
    }

    private static Creature Put(TestGame game, Player player, string name) =>
        (Creature)game.Place(player, name, ZoneType.Battlefield);

    private static void Exile(TestGame game, Creature victim)
    {
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(victim, ZoneType.Battlefield, ZoneType.Exile, victim.Controller!);
    }

    // CR 608.2b: with its only target illegal the spell does nothing, the other step included.
    [Theory]
    [InlineData("Moment of Triumph", 2)]
    [InlineData("Moment of Triumph", 4)]
    [InlineData("Titan's Strength", 4)]
    [InlineData("Desperate Lunge", 4)]
    [InlineData("Plunge into Winter", 4)]
    [InlineData("Ulcerate", 4)]
    [InlineData("Savor", 4)]
    public async Task WithTheOnlyTargetGone_NothingHappens(string name, int seats)
    {
        using var game = NewGame(seats);
        var victim = Put(game, game.Bob, "Grizzly Bears");
        var card = await Cast(game, name, victim);
        Exile(game, victim);
        var library = game.Alice.Zones.Library.GetCards().ToList();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        game.Alice.Zones.Library.GetCards().Should().Equal(library);
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty("no token is made");
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 115.6, 608.2b: "up to one" with none chosen does the other steps.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UpToOne_WithNoneChosen_DoesTheOtherSteps(int seats)
    {
        using var game = NewGame(seats);
        var theirs = Put(game, game.Bob, "Grizzly Bears");
        var library = game.Alice.Zones.Library.GetCards().Count();
        game.Script(game.Alice).QueueTargets([]);
        await Cast(game, "Plunge into Winter");
        await game.ResolveAsync();

        theirs.IsTapped.Should().BeFalse();
        (library - game.Alice.Zones.Library.GetCards().Count()).Should().Be(1);
    }

    // CR 704.3, 704.5f: a creature shrunk to nothing dies only after the steps that follow.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALethalShrink_DiesAfterTheLifeIsGained(int seats)
    {
        using var game = NewGame(seats);
        var victim = Put(game, game.Bob, "Grizzly Bears");
        var order = new List<string>();
        game.Services.EventBus.Subscribe<Majik.Core.Events.LifeChangedEvent>(_ => order.Add("life"));
        game.Services.EventBus.Subscribe<Majik.Core.Events.CardMovedEvent>(e =>
        {
            if (ReferenceEquals(e.Card, victim)) order.Add("died");
        });
        await Cast(game, "Moment of Craving", victim);
        await game.ResolveAsync();

        order.Should().Equal("life", "died");
    }

    // CR 611.2c, 514.2: the group is fixed as the spell resolves; a creature taken later keeps the change until cleanup,
    // and one that arrives later never has it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATeamPump_StaysOnTheCreaturesItFound(int seats)
    {
        using var game = NewGame(seats);
        var mine = Put(game, game.Alice, "Hill Giant");
        var theirs = Put(game, game.Bob, "Hill Giant");
        await Cast(game, "On the Job");
        await game.ResolveAsync();
        var late = Put(game, game.Alice, "Hill Giant");
        game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(mine, game.Bob));

        (mine.Power, mine.Toughness).Should().Be((5, 4));
        (theirs.Power, late.Power).Should().Be((3, 3));
        game.Services.Effects.ExpireEndOfTurn();
        (mine.Power, mine.Toughness).Should().Be((3, 3));
    }

    // CR 109.5: "creatures you control" counts what you control as the spell resolves, a borrowed one included.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CountersOnEachYouControl_ReachABorrowedCreature_AndStay(int seats)
    {
        using var game = NewGame(seats);
        var borrowed = Put(game, game.Bob, "Hill Giant");
        var theirs = Put(game, game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(borrowed, game.Alice));
        await Cast(game, "The Crystal's Chosen");
        await game.ResolveAsync();

        borrowed.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        theirs.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should().HaveCount(5)
            .And.OnlyContain(c => c.Counters.Count(CounterType.PlusOnePlusOne) == 1);
    }

    // CR 707.10c: a copy does both steps for its own controller, with its own target.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyWithANewTarget_DoesBothSteps(int seats)
    {
        using var game = NewGame(seats);
        var first = Put(game, game.Alice, "Hill Giant");
        var second = Put(game, game.Bob, "Hill Giant");
        await Cast(game, "Moment of Triumph", first);
        var copier = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        (await game.CastAsync(game.Bob, copier, game.Services.Stack.Top!)).Should().BeTrue();
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueTargets([second]);
        await game.ResolveAsync();

        (first.Power, second.Power).Should().Be((5, 5));
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((22, 22));
    }

    // CR 800.4a, 608.2b: the target's controller left, so nothing happens; the caster left, so the spell leaves.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConcession_AtFourSeats_LeavesNothingToDo(bool casterLeaves)
    {
        using var game = NewGame(4);
        var victim = Put(game, game.Bob, "Hill Giant");
        await Cast(game, "Moment of Triumph", victim);
        (casterLeaves ? game.Alice : game.Bob).LoseLife(20);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        if (casterLeaves) victim.Power.Should().Be(3);
        else game.Alice.LifeTotal.Should().Be(20);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // A fork taken with the spell on the stack finishes both steps itself and leaves the live game alone.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFork_FinishesBothSteps_AsTheGameDoes(int seats)
    {
        using var game = NewGame(seats);
        var mine = Put(game, game.Alice, "Hill Giant");
        await Cast(game, "Moment of Triumph", mine);
        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        var inFork = fork.State.PlayerFor(game.Alice);
        inFork.LifeTotal.Should().Be(22);
        inFork.Zones.Battlefield.GetCards().OfType<Creature>().Single().Power.Should().Be(5);
        (game.Alice.LifeTotal, mine.Power).Should().Be((20, 3), "the live game is unchanged");

        await game.ResolveAsync();
        (game.Alice.LifeTotal, mine.Power).Should().Be((22, 5));
    }
}
