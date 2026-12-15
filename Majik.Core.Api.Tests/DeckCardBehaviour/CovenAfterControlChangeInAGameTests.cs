using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "Guard")]
public sealed class CovenAfterControlChangeInAGameTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BobCanActivateCovenOnlyWhenHisCreaturesMeetTheCondition(bool bobHasCoven)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Bob, turn: 2);
        var sentinel = game.Place(game.Alice, "Sungold Sentinel");
        var treason = game.Place(game.Bob, "Act of Treason", ZoneType.Hand);
        var qualifyingPlayer = bobHasCoven ? game.Bob : game.Alice;
        game.Place(qualifyingPlayer, "Llanowar Elves");
        game.Place(qualifyingPlayer, "Grizzly Bears");
        if (!bobHasCoven) game.Place(game.Alice, "Shivan Dragon");

        game.AddMana(game.Bob, "1W");
        // Start after announcement. Act of Treason is still refused at cast
        // time by #4229, so use the game's bound spell on the stack.
        var context = game.Context(game.Bob);
        var definition = context.SpellDefinitions!(treason, game.Bob);
        definition.Should().NotBeNull();
        IReadOnlyList<IReadOnlyList<object>> targets = [[sentinel]];
        var effects = definition!.EffectFactory(new ChosenSpellParams(
            null, null, targets, PaymentPlan.Empty, AllPlayers: game.Players, Caster: game.Bob));
        var spell = game.PushSpell(game.Bob, treason, effects.ToArray());
        spell.AnnouncedTargets = targets;
        spell.RetargetRequests = definition.TargetRequests;
        await game.ResolveAsync();
        sentinel.Owner.Should().BeSameAs(game.Alice);
        sentinel.Controller.Should().BeSameAs(game.Bob);

        var coven = sentinel.Abilities.OfType<ActivatedAbility>().Single();
        var offer = PriorityLegalActions.Build(game.Context(game.Bob)).ActivatableAbilities;
        offer.Any(a => a.AbilityId == coven.Id).Should().Be(bobHasCoven);
        (await game.ActivateAsync(game.Bob, coven)).Should().Be(bobHasCoven);
        game.Context(game.Bob).Stack.Count.Should().Be(bobHasCoven ? 1 : 0);
    }
}
