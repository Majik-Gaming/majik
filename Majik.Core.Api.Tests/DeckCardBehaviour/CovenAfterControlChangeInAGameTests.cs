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

        game.AddMana(game.Bob, "2R");
        (await game.CastAsync(game.Bob, treason, sentinel)).Should().BeTrue();
        await game.ResolveAsync();
        game.AddMana(game.Bob, "1W");
        sentinel.Owner.Should().BeSameAs(game.Alice);
        sentinel.Controller.Should().BeSameAs(game.Bob);

        var coven = sentinel.Abilities.OfType<ActivatedAbility>().Single();
        var offer = PriorityLegalActions.Build(game.Context(game.Bob)).ActivatableAbilities;
        offer.Any(a => a.AbilityId == coven.Id).Should().Be(bobHasCoven);
        (await game.ActivateAsync(game.Bob, coven)).Should().Be(bobHasCoven);
        game.Context(game.Bob).Stack.Count.Should().Be(bobHasCoven ? 1 : 0);
    }
}
