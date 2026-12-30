using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GristLoyaltyInAGameTests
{
    internal const string Grist = "Grist, the Hunger Tide";

    [Fact]
    [Validates(Grist, 4)]
    public async Task CountedLifeLossSparesTeammate()
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        var walker = (Permanent)game.Place(game.Alice, Grist);
        game.Place(game.Alice, Grist, ZoneType.Graveyard);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);
        walker.Counters.Add(CounterType.Loyalty, 3);
        game.SetTurn(game.Alice);

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(
            walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == -5), [])))
            .Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(1);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(20, "a teammate is not an opponent (CR 102.3)");
        game.Carol.LifeTotal.Should().Be(18);
        game.Players[3].LifeTotal.Should().Be(18);
    }
}


