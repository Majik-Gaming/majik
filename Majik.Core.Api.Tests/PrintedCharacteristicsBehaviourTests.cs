using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Behaviour that follows from a printed characteristic, checked in a real
/// game through <see cref="GameFacade"/> with deck-built cards. The
/// characteristics themselves are covered for every built-in deck permanent
/// by <see cref="PrintedCharacteristicsInPlayTests"/>.
/// </summary>
public sealed class PrintedCharacteristicsBehaviourTests
{
    private static readonly ICardRepository Repo = new EmbeddedCardRepository();

    private static ICard Shell(string name) => DeckCardShellBuilder.Build(Repo.GetByName(name)!);

    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public async Task HallOfStormGiants_EntersTapped_OnlyWithTwoOrMoreOtherLands(int otherLands, bool tapped)
    {
        // CR 614.1c — "If you control two or more other lands, this land enters tapped."
        var deck = new List<ICard> { Shell("Hall of Storm Giants") };
        for (var i = 0; i < otherLands; i++) deck.Add(Shell("Island"));
        var facade = GameFacade.Create("Alice", "Bob", deck, Array.Empty<ICard>(), cardRepo: Repo);
        var alice = facade.Alice;
        foreach (var island in alice.Zones.Library.GetCards().Concat(alice.Zones.Hand.GetCards())
                     .Where(c => c.Name == "Island").ToList())
            Move(alice, island, ZoneType.Battlefield);
        var hall = (Permanent)alice.Zones.Library.GetCards().Concat(alice.Zones.Hand.GetCards())
            .Single(c => c.Name == "Hall of Storm Giants");
        Move(alice, hall, ZoneType.Hand);

        await facade.StartAsync();
        await facade.SubmitAsync(new PlayLandCommand(hall.InstanceId) { PlayerId = alice.Id });

        alice.Zones.Battlefield.GetCards().Should().Contain(hall);
        hall.IsTapped.Should().Be(tapped);
    }

    [Fact]
    public async Task DeckBuiltUrzasLands_InPlay_AssembleTron()
    {
        // CR 205.3i, 605.3b: the type line supplies both land types of each witness.
        var names = new[] { "Urza's Tower", "Urza's Mine", "Urza's Power Plant" };
        var facade = GameFacade.Create("Alice", "Bob", names.Select(Shell).ToList(), Array.Empty<ICard>(), cardRepo: Repo);
        var alice = facade.Alice;
        foreach (var land in alice.Zones.Library.GetCards().Concat(alice.Zones.Hand.GetCards()).ToList())
            Move(alice, land, ZoneType.Battlefield);

        await facade.StartAsync();

        var battlefield = alice.Zones.Battlefield.GetCards().ToList();
        battlefield.Single(c => c.Name == "Urza's Mine").HasSubtype(Majik.Core.Cards.Types.CardSubtype.Mine).Should().BeTrue();
        battlefield.Single(c => c.Name == "Urza's Power Plant").HasSubtype(Majik.Core.Cards.Types.CardSubtype.PowerPlant).Should().BeTrue();
        battlefield.Single(c => c.Name == "Urza's Tower").HasSubtype(Majik.Core.Cards.Types.CardSubtype.Tower).Should().BeTrue();
        var tower = battlefield.Single(c => c.Name == "Urza's Tower");
        await facade.SubmitAsync(new ActivateManaAbilityCommand(tower.InstanceId, "C") { PlayerId = alice.Id });
        alice.ManaPool.Colorless.Should().Be(3);
    }
    [Fact]
    public async Task Subtlety_CostsTwoBlueBlue_SoFourLandsWithOneBlueSourceCannotCastIt()
    {
        // CR 202.1 / 601.2f — the printed cost is {2}{U}{U}.
        var deck = new List<ICard> { Shell("Subtlety"), Shell("Island"), Shell("Mountain"), Shell("Mountain"), Shell("Mountain") };
        var facade = GameFacade.Create("Alice", "Bob", deck, Array.Empty<ICard>(), cardRepo: Repo);
        var alice = facade.Alice;
        foreach (var land in alice.Zones.Library.GetCards().Concat(alice.Zones.Hand.GetCards()).OfType<Land>().ToList())
            Move(alice, land, ZoneType.Battlefield);
        var subtlety = alice.Zones.Library.GetCards().Concat(alice.Zones.Hand.GetCards()).Single(c => c.Name == "Subtlety");
        Move(alice, subtlety, ZoneType.Hand);

        var prompts = new List<Majik.Core.Api.Dtos.PromptDto>();
        facade.SubscribePrompts(prompts.Add);
        await facade.StartAsync();

        var priority = prompts.Last(p => p.LegalActions != null);
        priority.LegalActions!.CastableCardIds.Should().NotContain(subtlety.InstanceId,
            "one blue source cannot pay {U}{U}");
    }

    private static void Move(Majik.Core.Players.Player owner, ICard card, ZoneType to)
    {
        owner.Game!.Place(owner, card, to);
    }
}
