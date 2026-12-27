using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class OpponentAttackThresholdInAGameTests
{
    internal const string Head = "Whenever an opponent attacks with creatures";
    internal const string If = "if two or more of those creatures are attacking you and/or planeswalkers you control";

    // CR 508.3–4, 603.4: one firing for the whole declaration, with a live check when it resolves.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeclarationSplitAcrossDefendersChecksTheThresholdTwice(bool removeAttacker)
    {
        using var game = Table(4);
        Listener(game, game.Bob);
        var first = Creature(game);
        var second = Creature(game);
        var walker = (Permanent)game.Place(game.Bob, "Karn, the Great Creator");
        var hand = Hand(game.Bob);

        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice,
            (first, game.Bob), (second, walker), (Creature(game), game.Carol), (Creature(game), game.Carol));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        using (game.Game.EnterScope())
        {
            Assert.Single(game.Services.Stack.GetAll());
            if (removeAttacker)
            {
                game.Leave(second, ZoneType.Graveyard);
                game.Game.Combat!.PutAttacking(Creature(game), AttackTarget.Player(game.Bob));
            }
        }

        await game.ResolveAsync();
        Assert.Equal(hand + (removeAttacker ? 0 : 1), Hand(game.Bob));
        Assert.Equal(0, Hand(game.Carol));
    }

    [Theory]
    [InlineData("redirect away", 0)]
    [InlineData("redirect swap", 1)]
    [InlineData("blink", 0)]
    [InlineData("walker leaves", 0)]
    [InlineData("walker stolen", 0)]
    [InlineData("source stolen", 1)]
    [InlineData("source leaves", 1)]
    public async Task TheCheckUsesCurrentDefendersAndTheFiringsController(string response, int draws)
    {
        using var game = Table(4);
        var source = Listener(game, game.Bob);
        var first = Creature(game);
        var second = Creature(game);
        var third = Creature(game);
        var walker = (Permanent)game.Place(game.Bob, "Karn, the Great Creator");
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice,
            (first, game.Bob), (second, walker), (third, game.Carol));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        using (game.Game.EnterScope())
        {
            var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
            Assert.Equal(3, firing.TriggeringObjects.Count);
            var combat = game.Game.Combat!;
            switch (response)
            {
                case "redirect away": Assert.True(combat.Reselect(second.Ref, AttackTarget.Player(game.Carol))); break;
                case "redirect swap":
                    Assert.True(combat.Reselect(second.Ref, AttackTarget.Player(game.Carol)));
                    Assert.True(combat.Reselect(third.Ref, AttackTarget.Player(game.Bob)));
                    break;
                case "blink":
                    game.Leave(second, ZoneType.Exile);
                    game.MoveOntoBattlefield(game.Alice, second);
                    combat.PutAttacking(second, AttackTarget.Player(game.Bob));
                    break;
                case "walker leaves": game.Leave(walker, ZoneType.Exile); break;
                case "walker stolen": walker.ChangeController(game.Carol); break;
                case "source stolen": source.ChangeController(game.Carol); break;
                case "source leaves": game.Leave(source, ZoneType.Graveyard); break;
            }
        }

        await game.ResolveAsync();
        Assert.Equal(draws, Hand(game.Bob));
        Assert.Equal(0, Hand(game.Carol));
    }

    [Fact]
    public async Task ARedirectCannotCreateATriggerThatMissedTheDeclaration()
    {
        using var game = Table(4);
        Listener(game, game.Bob);
        var other = Creature(game);
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice,
            (Creature(game), game.Bob), (other, game.Carol));
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        game.Script(game.Bob).QueueTargets([other]);
        game.Script(game.Bob).QueueChoice(_ => [game.Bob]);
        await MangaraInAGameTests.Cast(game, game.Bob, "Misleading Signpost");
        await game.ResolveAsync();
        Assert.Equal(AttackTarget.Player(game.Bob), game.Game.Combat!.AttackOf(other)!.Target);
        Assert.Equal(0, Hand(game.Bob));
    }

    [Fact]
    public async Task AProtectedBattleAndATeammatesPlaneswalkerDoNotCount()
    {
        using var game = Table(4, ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 1).Add(2, 1).Add(3, 2));
        Listener(game, game.Bob);
        var teammate = (Permanent)game.Place(game.Carol, "Karn, the Great Creator");
        var owner = game.Players[3];
        game.Script(owner).QueueChoice(_ => [game.Bob]);
        var battle = (Permanent)await game.EnterAsync(owner, "Invasion of Gobakhan // Lightshield Array");
        Assert.Equal(game.Bob.Id, battle.BattleProtectorId);
        await DefendingPlayerDamageInAGameTests.Attack(game, game.Alice,
            (Creature(game), game.Bob), (Creature(game), teammate), (Creature(game), battle));
        Assert.Equal(0, Hand(game.Bob));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeclarationCanTriggerForTwoDefendersAndTheAttackerCanLeave(bool concedes)
    {
        using var game = Table(4);
        Listener(game, game.Bob);
        Listener(game, game.Carol);
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice,
            (Creature(game), game.Bob), (Creature(game), game.Bob),
            (Creature(game), game.Carol), (Creature(game), game.Carol));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        Assert.Equal(2, game.Services.Stack.GetAll().Count());

        var departure = concedes ? game.Game.ConcedeWhenNextChecked(game.Alice) : Task.CompletedTask;
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);
        Assert.Equal(concedes ? 0 : 1, Hand(game.Bob));
        Assert.Equal(concedes ? 0 : 1, Hand(game.Carol));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyChecksItsOwnDefenderAndAnIndependentForkDoesTheSame(bool copiedControllerQualifies)
    {
        using var game = Table(4);
        Listener(game, game.Bob);
        var walker = (Permanent)game.Place(game.Bob, "Karn, the Great Creator");
        var secondWalker = (Permanent)game.Place(game.Bob, "Nissa, Who Shakes the World");
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice,
            (Creature(game), walker), (Creature(game), secondWalker), (Creature(game), game.Carol),
            (Creature(game), copiedControllerQualifies ? game.Carol : game.Players[3]));

        var waiting = PutCountersCostInAGameTests.Fork(PutCountersCostInAGameTests.Fork(game.Game).Game);
        Assert.True(waiting.State.IsComplete);
        using (waiting.Driver.Open()) await waiting.Driver.PriorityRoundAsync();
        Assert.Equal(1, Hand(waiting.Game.Players[1]));
        Assert.Equal(0, Hand(game.Bob));

        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        using (game.Game.EnterScope())
        {
            var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, game.Carol, game.Services.EventBus);
        }
        var withCopies = PutCountersCostInAGameTests.Fork(PutCountersCostInAGameTests.Fork(game.Game).Game);
        Assert.True(withCopies.State.IsComplete);
        using (withCopies.Driver.Open()) await withCopies.Driver.PriorityRoundAsync();
        await game.ResolveAsync();
        Assert.Equal(1, Hand(game.Bob));
        Assert.Equal(copiedControllerQualifies ? 1 : 0, Hand(game.Carol));
        Assert.Equal(Hand(game.Bob), Hand(withCopies.Game.Players[1]));
        Assert.Equal(Hand(game.Carol), Hand(withCopies.Game.Players[2]));
    }

    [Theory]
    [InlineData("Whenever you attack with creatures", If)]
    [InlineData(Head, "if two or more of those creatures attacked you")]
    [InlineData(Head, "if two or more of those creatures are attacking you and/or battles you protect")]
    [InlineData("Whenever an opponent attacks you with creatures", If)]
    public void AChangedSubjectOrConditionIsRefused(string head, string condition)
    {
        Assert.Null(TriggerProductGame.TryFrame(head, condition + ", draw a card"));
    }

    [Fact]
    public void TheJoinedThatOpponentInstructionStaysUnread()
    {
        Assert.Null(TriggerProductGame.TryFrame(Head, If + ", that opponent loses 3 life and you draw a card"));
    }

    internal static Permanent Listener(TestGame game, Player owner)
    {
        var frame = TriggerProductGame.Frame(Head, If + ", draw a card");
        var card = CardDefinition.Artifact("Declaration watcher", "").WithAbility(frame).Build();
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(card, owner));
    }

    internal static TestGame Table(int seats, ImmutableDictionary<int, int>? teams = null)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Island", 12)]);
        var game = seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat, seatTeams: teams);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        return game;
    }

    internal static Permanent Creature(TestGame game)
    {
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        creature.ClearSummoningSickness();
        return creature;
    }

    internal static int Hand(Player player) => player.Zones.Hand.GetCards().Count();
}
