using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class WatchedCombatHitsInAGameTests
{
    private const string EdricLine =
        "Whenever a creature deals combat damage to one of your opponents, its controller may draw a card.";

    // CR 603.2c, 603.5: each creature that hits Carol gives Bob an independent choice.
    [Fact]
    public async Task TwoHitsOnAnotherOpponentGiveTheirControllerTwoChoices()
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(4);
        var watcher = CardDefinition.Creature("Fixture Watcher", "{1}{G}{U}", 2, 2);
        if (new TriggeredFrameFamily().Read(new Phrase(EdricLine), Grammar.Engine.Start()) is { } frame)
            watcher.WithAbility(frame);
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(watcher.Build(), game.Alice));

        var bob = game.Bob;
        var carol = game.Players[2];
        game.SetTurn(bob);
        game.Script(bob).QueueAttackers(new CombatPlan([
            new AttackerDeclaration(CombatDamageHits.Attacker(game, bob, ""), carol),
            new AttackerDeclaration(CombatDamageHits.Attacker(game, bob, ""), carol),
            new AttackerDeclaration(CombatDamageHits.Attacker(game, bob, ""), game.Alice),
        ]));

        game.Script(bob).QueueYesNo(true);
        game.Script(bob).QueueYesNo(false);
        var bobHand = 0;
        var aliceHand = 0;
        game.Script(bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            bobHand = bob.Zones.Hand.Count;
            aliceHand = game.Alice.Zones.Hand.Count;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(bob);

        Assert.Equal((19, 18), (game.Alice.LifeTotal, carol.LifeTotal));
        Assert.Equal(["Draw a card?", "Draw a card?"], game.Script(bob).YesNoAsked);
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        Assert.Equal(bobHand + 1, bob.Zones.Hand.Count);
        Assert.Equal(aliceHand, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public async Task TheFiringKeepsItsDamagedPlayerWhileTheDealerChangesControllerOrLeaves()
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(4);
        var alice = game.Alice;
        var bob = game.Bob;
        var carol = game.Carol;
        var dave = game.Players[3];
        var watcher = CardDefinition.Enchantment("Fixture Watcher", "");
        var frame = Assert.IsType<TriggeredAbilityDef>(
            new TriggeredFrameFamily().Read(new Phrase(EdricLine), Grammar.Engine.Start()));
        var edric = (Permanent)game.Place(alice, DefinitionBuild.Build(watcher.WithAbility(frame).Build(), alice));
        var transferred = CombatDamageHits.Attacker(game, bob, "");
        var removed = CombatDamageHits.Attacker(game, bob, "");
        game.SetTurn(bob);
        game.Script(bob).QueueAttackers(new CombatPlan([new(transferred, carol), new(removed, carol)]));
        game.Script(bob).QueueYesNo(true);
        game.Script(dave).QueueYesNo(true);
        var checkedStack = false;
        game.Script(bob).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();
            Assert.Equal(2, firings.Length);
            Assert.All(firings, firing =>
            {
                Assert.Same(alice, firing.Controller);
                Assert.Same(carol, firing.TriggeringPlayer);
            });
            transferred.ChangeController(dave);
            game.Leave(removed, ZoneType.Exile);
            game.Leave(edric, ZoneType.Graveyard);
            checkedStack = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(bob);

        Assert.True(checkedStack);
        Assert.Single(game.Script(bob).YesNoAsked);
        Assert.Single(game.Script(dave).YesNoAsked);
        Assert.Empty(game.Script(alice).YesNoAsked);
        Assert.Empty(game.Script(carol).YesNoAsked);
    }

    [Fact]
    public async Task AFilteredGroupFiresOncePerRecipientAndDamageStep()
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(4);
        var you = game.Alice;
        const string line = "Whenever one or more creatures you control with +1/+1 counters on them deal combat damage to a player, draw a card.";
        var frame = Assert.IsType<TriggeredAbilityDef>(
            new TriggeredFrameFamily().Read(new Phrase(line), Grammar.Engine.Start()));
        game.Place(you, DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Watcher", "").WithAbility(frame).Build(), you));
        var doubleStrike = new WatchedCreatureFixtures.Creature(Power: 1, Keyword: "Double strike").Place(game, you);
        var regular = CombatDamageHits.Attacker(game, you, "");
        var another = CombatDamageHits.Attacker(game, you, "");
        var excluded = CombatDamageHits.Attacker(game, you, "");
        foreach (var counted in new[] { doubleStrike, regular, another })
        {
            counted.Counters.Add(CounterType.PlusOnePlusOne, 1);
            counted.ClearSummoningSickness();
        }
        game.Script(you).QueueAttackers(new CombatPlan([
            new(doubleStrike, game.Bob), new(regular, game.Bob), new(another, game.Carol),
            new(excluded, game.Players[3]),
        ]));
        var hand = 0;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            hand = you.Zones.Hand.Count;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(hand + 3, you.Zones.Hand.Count);
        Assert.Equal((14, 18, 19), (game.Bob.LifeTotal, game.Carol.LifeTotal, game.Players[3].LifeTotal));
    }
}
