using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.CardData.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using AttackerDeclaration = Majik.Core.Players.Agents.AttackerDeclaration;

namespace Majik.Core.Tests.Combat;

public sealed class LeavesCombatPlaneswalkerTests
{
    // CR 506.4c — no playable card makes a planeswalker stop being one in the middle of combat, so
    // the type is taken away by the effect a card would create.
    [Fact]
    public async Task Rule506_4c_AnAttackedPlaneswalkerThatStopsBeingOne_IsNoLongerAttacked()
    {
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains"]), bob: new(Deck: ["Plains", "Plains"]));
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        var koth = (Permanent)game.Place(bob, "Koth of the Hammer");
        var loyalty = koth.GetEffectiveLoyalty();
        var script = game.Script(alice);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(bears, koth)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.PushSpell(alice, new Instant("Stop being a planeswalker", "{0}"),
                new Effect("Stop being a planeswalker", ctx =>
                {
                    game.Services.Effects.Register(new DefinedEffect(
                        new ContinuousEffectDef(Selector.Source,
                            [new LayerPart.Type(TypeChange.Remove(types: [CardType.Planeswalker]))],
                            DurationDef.UntilEndOfTurn),
                        Layer.Type, koth, fromItself: true, whileOnBattlefield: true));
                    return ValueTask.CompletedTask;
                }));
            return PriorityAction.Pass;
        });
        object? defender = "unread";
        var attacking = false;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            defender = game.Game.Combat!.DefenderOf(bears);
            attacking = bears.IsAttacking();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(alice);

        attacking.Should().BeTrue("it goes on attacking nothing");
        defender.Should().BeNull("CR 506.4c");
        koth.GetEffectiveLoyalty().Should().Be(loyalty);
        bob.LifeTotal.Should().Be(20);
    }
}
