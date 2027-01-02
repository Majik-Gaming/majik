using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 701.17c: an instruction that refers to a milled card finds it in the public zone it moved to from the
/// library, also when a replacement sent it to exile. Nothing left a graveyard when it is taken from there.</summary>
[WholeCards.OwnCardRows("Checks public, hidden and face-down destinations when replacements redirect a mill.")]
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

    // CR 406.3a: a card exiled face down has no characteristics, so it is no land card to take.
    [Theory]
    [InlineData(Insight)]
    [InlineData("Patient Naturalist")]
    public async Task ACardExiledFaceDownIsNotFound(string name)
    {
        var game = new TestGame(alice: new(Deck: ["Forest", "Lightning Bolt", "Lightning Bolt", "Lightning Bolt"]));
        var forest = (Card)game.Alice.Zones.Library.CardsView[0];
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == forest && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        game.Services.EventBus.Subscribe((CardMovedEvent move) =>
        {
            if (move.Card == forest && move.ToZone == ZoneType.Exile) forest.MarkExiledFaceDown([]);
        });

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        forest.IsExiledFaceDown.Should().BeTrue();
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    // CR 701.17c: "if an Insect card was milled this way" is true of one exiled instead, so the process repeats.
    [Fact]
    public async Task Grist_CountsAnInsectCardThatWasExiledInstead()
    {
        var game = new TestGame(alice: new(Deck: ["Nantuko Husk", "Forest", "Island"]));
        game.Place(game.Bob, "Rest in Peace");
        var grist = (Planeswalker)game.Place(game.Alice, "Grist, the Hunger Tide");
        game.SetTurn(game.Alice, turn: 2);
        var plus = grist.Abilities.OfType<LoyaltyAbility>().Single(ability => ability.LoyaltyChange == 1);

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(plus, []))).Should().BeTrue();
        await game.ResolveAsync();

        grist.Loyalty.Should().Be(3 + 1 + 1);
        Names(game.Alice.Zones.Battlefield).Count(name => name == "Insect Token").Should().Be(2);
        Names(game.Alice.Zones.Library).Should().Equal("Island");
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
        game.Alice.Zones.Battlefield.GetCards().Select(c => c.Name).Should().NotContain("Treasure Token");
    }
}
