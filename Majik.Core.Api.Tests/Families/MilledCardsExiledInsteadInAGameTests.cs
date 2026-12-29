using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 701.17c: an instruction that refers to a milled card finds it in the public zone it moved to from the
/// library, also when a replacement sent it to exile. Nothing left a graveyard when it is taken from there.</summary>
public sealed class MilledCardsExiledInsteadInAGameTests
{
    private const string Insight = "Dredger's Insight";
    private static readonly string[] Top = ["Grizzly Bears", "Lightning Bolt", "Forest", "Giant Growth", "Island"];

    private static string[] Names(IZone zone) => zone.GetCards().Select(c => c.Name).ToArray();

    [Theory]
    [InlineData("Rest in Peace", false)]
    [InlineData("Leyline of the Void", true)]
    public async Task DredgersInsight_OffersTheCardsThatWereExiledInstead_AndNoLifeIsGained(string replacement, bool opponents)
    {
        var game = new TestGame(alice: new(Deck: Top));
        game.Place(opponents ? game.Bob : game.Alice, replacement, ZoneType.Battlefield);
        var insight = game.Place(game.Alice, Insight, ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        IReadOnlyList<ICard>? offered = null;
        game.Script(game.Alice).QueueFromRevealed((_, eligible) =>
        {
            offered = eligible;
            return eligible.Single(c => c.Name == "Grizzly Bears");
        });

        (await game.CastAsync(game.Alice, insight)).Should().BeTrue();
        await game.ResolveAsync();

        offered.Should().NotBeNull("the milled cards lie face up in exile");
        offered!.Select(c => c.Name).Should().Equal("Grizzly Bears", "Forest");
        Names(game.Alice.Zones.Hand).Should().Equal("Grizzly Bears");
        Names(game.Alice.Zones.Exile).Should().BeEquivalentTo("Lightning Bolt", "Forest", "Giant Growth");
        game.Alice.LifeTotal.Should().Be(20, "nothing left the graveyard");
    }

    [Fact]
    public async Task DredgersInsight_ACardSentToAHiddenZoneIsNotOffered()
    {
        var game = new TestGame(alice: new(Deck: Top));
        var bears = game.Alice.Zones.Library.CardsView[0];
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == bears && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Hand }));
        var insight = game.Place(game.Alice, Insight, ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        IReadOnlyList<ICard>? offered = null;
        game.Script(game.Alice).QueueFromRevealed((_, eligible) =>
        {
            offered = eligible;
            return null;
        });

        (await game.CastAsync(game.Alice, insight)).Should().BeTrue();
        await game.ResolveAsync();

        offered!.Select(c => c.Name).Should().Equal("Forest");
    }

    [Theory]
    [InlineData("Rest in Peace", false)]
    [InlineData("Leyline of the Void", true)]
    public async Task PatientNaturalist_TakesALandThatWasExiledInstead_AndMakesNoTreasure(string replacement, bool opponents)
    {
        var game = new TestGame(alice: new(Deck: Top));
        game.Place(opponents ? game.Bob : game.Alice, replacement, ZoneType.Battlefield);

        await game.EnterAsync(game.Alice, "Patient Naturalist");
        await game.ResolveAsync();

        Names(game.Alice.Zones.Hand).Should().Equal("Forest");
        game.Alice.Zones.Battlefield.GetCards().Select(c => c.Name).Should().NotContain("Treasure");
    }
}
