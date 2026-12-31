using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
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
}
