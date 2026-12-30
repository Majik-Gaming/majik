using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>Pernicious Deed is sacrificed as a cost of its activation. The sweep is proved in a real game
/// (AnnouncedXInAGameTests).</summary>
public class PerniciousDeedTests
{
    [Fact]
    public async Task Activating_SacrificesTheDeedAsACost()
    {
        // CR 602.2b, 701.21a — paid as it is activated, before anything resolves.
        using var game = new TestGame();
        var captured = game.Record<Majik.Core.Events.PermanentSacrificedEvent>();
        var deed = (Enchantment)game.Place(game.Alice, "Pernicious Deed");

        game.Script(game.Alice).QueueX(0);
        (await game.ActivateAsync(game.Alice, deed.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();

        captured.Should().ContainSingle().Which.SacrificingPlayer.Should().BeSameAs(game.Alice);
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(deed);
    }
}
