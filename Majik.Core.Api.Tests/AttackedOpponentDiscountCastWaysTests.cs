using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class AttackedOpponentDiscountCastWaysTests
{
    private const string Spell = AttackedOpponentsReductionLineGames.FastForward;

    [Theory]
    [InlineData("Past in Flames", "3R", ZoneType.Graveyard, ZoneType.Exile)]
    [InlineData("Reckless Impulse", "1R", ZoneType.Library, ZoneType.Graveyard)]
    public async Task TheDiscountAppliesToPermittedCastsOutsideTheHand(string grant, string mana, ZoneType start, ZoneType end)
    {
        using var game = Table.New(deck: ["Forest", "Forest", "Forest", "Forest"]);
        var alice = game.Alice;
        var spell = game.Place(alice, Spell, start);
        if (start == ZoneType.Library)
        {
            alice.Zones.Library.RemoveCard(spell);
            alice.Zones.Library.InsertCardAt(1, spell); // The preceding card is the turn's draw.
        }
        var permission = game.Place(alice, grant, ZoneType.Hand);
        var attacker = (Permanent)game.Place(alice, "Grizzly Bears");
        game.Script(alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(alice, mana);
            return new PriorityAction.CastSpell(permission, []);
        });
        game.Script(alice).QueuePriorityAt(StepStateType.PostCombatMain, context =>
        {
            var offered = Assert.Single(CastOptions.Candidates(alice, context), option => option.Card == spell);
            Assert.Equal("{3}{R}", offered.ManaCost.ToBraceString());
            Assert.Equal(start == ZoneType.Graveyard, offered.Alternative is FlashbackAlternativeCost);
            game.AddMana(alice, "3R");
            return new PriorityAction.CastSpell(spell, [], AlternativeCost: offered.Alternative);
        });

        await game.RunTurnAsync(alice);

        Assert.Equal(end, spell.Zone);
    }

    [Fact]
    public async Task ACopyHasNoAdditionalPaymentOrCast()
    {
        using var game = Table.New(deck: ["Forest", "Forest", "Forest", "Forest"]);
        var alice = game.Alice;
        var bob = game.Bob;
        var original = game.Place(alice, Spell, ZoneType.Hand);
        var twincast = game.Place(bob, "Twincast", ZoneType.Hand);
        var attacker = (Permanent)game.Place(alice, "Grizzly Bears");
        var other = (Permanent)game.Place(bob, "Grizzly Bears");
        var cast = game.Record<SpellCastEvent>();
        var copied = game.Record<SpellCopiedEvent>();
        game.Script(alice).QueueAttackers(new CombatPlan([new(attacker, bob)]));
        game.Script(alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            game.AddMana(alice, "3R");
            return new PriorityAction.CastSpell(original, []);
        });
        game.Script(bob).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            game.AddMana(bob, "UU");
            game.Script(bob).QueueTargets([game.Services.Stack.Top!]);
            return new PriorityAction.CastSpell(twincast, []);
        });

        await game.RunTurnAsync(alice);

        Assert.Equal([original, twincast], cast.Select(e => e.Spell.Card));
        Assert.Equal(Spell, Assert.Single(copied).Spell.Card.Name);
        Assert.Equal([bob.Id], game.Game.GoaderIdsInTurnOrder(attacker));
        Assert.Equal([alice.Id], game.Game.GoaderIdsInTurnOrder(other));
    }
}
