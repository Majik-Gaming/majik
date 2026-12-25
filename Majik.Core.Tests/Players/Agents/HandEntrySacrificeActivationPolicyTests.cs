using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Players.Agents;

/// <summary>A sacrifice that buys an entry from the hand is weighed against the best card it may put in (CR 601.2h,
/// 608.2d): bots keep their creatures when the hand has nothing worth them.</summary>
public sealed class HandEntrySacrificeActivationPolicyTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("Grizzly Bears", false)]
    [InlineData("Emrakul, the Aeons Torn", true)]
    public void AkulIsActivatedOnlyForACardWorthThreeCreatures(string? held, bool worth)
    {
        using var game = new TestGame();
        var akul = (Permanent)game.Place(game.Alice, "Akul the Unrepentant", ZoneType.Battlefield);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        if (held is not null) game.Place(game.Alice, held, ZoneType.Hand);

        CreatureSacrificeActivationPolicy.WorthActivating(
                akul.Abilities.OfType<ActivatedAbility>().Single(), game.Alice, game.Players)
            .Should().Be(worth);
    }
}
