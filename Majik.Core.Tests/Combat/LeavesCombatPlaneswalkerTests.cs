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

    // CR 506.4 — at once, not at the next check: what the same resolution (or a mana ability during a
    // payment) reads after the sacrifice no longer sees the god attacking.
    [Fact]
    public async Task Rule506_4_ASacrificeThatEndsAGodsDevotion_TakesItOutForTheRestOfTheResolution()
    {
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains"]), bob: new(Deck: ["Plains", "Plains"]));
        var alice = game.Alice;
        var heliod = (Permanent)game.Place(alice, "Heliod, Sun-Crowned");
        game.Place(alice, "Glorious Anthem");
        var knight = game.Place(alice, "White Knight");
        var script = game.Script(alice);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(heliod, game.Bob)]));
        bool? before = null, creature = null, after = null;
        var attackers = -1;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.PushSpell(alice, new Instant("Sacrifice, then count", "{0}"),
                new Effect("Sacrifice, then count", ctx =>
                {
                    before = heliod.IsAttacking();
                    game.Services.Zones.Sacrifice(knight, alice);
                    creature = heliod.IsEffectivelyCreature();
                    after = heliod.IsAttacking();
                    attackers = game.Game.Combat!.AttackingCreatures().Count;
                    return ValueTask.CompletedTask;
                }));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(alice);

        before.Should().BeTrue();
        creature.Should().BeFalse();
        after.Should().BeFalse("CR 506.4");
        attackers.Should().Be(0);
        game.Bob.LifeTotal.Should().Be(20);
    }
}
