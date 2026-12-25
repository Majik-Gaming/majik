using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Bot.Tests.Search;

/// <summary>#4417 — a transformed permanent is named after its back face
/// (CR 712.6d) and is still the decklist's front-face card.</summary>
public class DeterminizationTransformedCardTests
{
    [Fact]
    public void Resample_ATransformedPermanent_CountsAsItsDecklistCard()
    {
        var game = new TestGame();
        var self = game.Alice;
        var opp = game.Bob;
        var delver = DelverOfSecretsFactory.Create(opp);
        game.Place(opp, delver);
        delver.MdfcState!.Transform();
        var factory = new ScryfallCardFactory(new EmbeddedCardRepository());
        game.Place(opp, factory.Create("Island", opp), ZoneType.Hand);

        DeterminizationSampler.Resample(new[] { self, opp }, self.Id,
            new[] { "Delver of Secrets", "Island" }, worldSeed: 1);

        opp.Zones.Hand.GetCards().Concat(opp.Zones.GetZone(ZoneType.Library).GetCards())
            .Select(c => c.Name).Should().Equal(["Island"], "the only Delver is on the battlefield");
    }

    // CR 708.5 — the searched player may not look at a card manifested by an opponent: the guess at that
    // opponent's hand and library must not be one Delver short because the bot was told which card it is.
    [Fact]
    public void Resample_AnOpponentsManifestedCard_IsNotCountedAsSeen()
    {
        using var game = new TestGame();
        game.Place(game.Bob, DelverOfSecretsFactory.Create(game.Bob), ZoneType.Library);
        var manifested = Majik.Core.Effects.ManifestEffect.Resolve(game.Bob, game.Services.Zones)!;
        manifested.IsFaceDown.Should().BeTrue();

        DeterminizationSampler.Resample([game.Alice, game.Bob], game.Alice.Id,
            ["Delver of Secrets", "Island"], worldSeed: 1);

        game.Bob.Zones.Hand.GetCards().Concat(game.Bob.Zones.Library.GetCards())
            .Select(c => c.Name).Should().HaveCount(2).And.Contain(name => name.StartsWith("Delver of Secrets"));
    }
}
