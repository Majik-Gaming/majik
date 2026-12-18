using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 603.6c, 607.2a, 400.7, 109.5 — "When this creature leaves the battlefield, put the exiled card into its owner's hand",
/// played on the creature that hides a card with hideaway. The card goes to the hand of its owner, whoever controls the
/// creature as it leaves; an object that exiled nothing returns nothing; a returned or copied creature reads only the
/// cards its own object exiled.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(LeavesReturnExiledFamily))]
[PlaysFamily("leaves-return-exiled")]
public sealed partial class LeavesReturnExiledLinesInAGameTests
{
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("leaves-return-exiled");
    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;

    public static TheoryData<string> Cards() => Family.Cards();

    private static readonly string[] Lands = ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Forest", "Island"];

    private static async Task<(TestGame Game, Permanent Bearer, Card Hidden)> WithAHiddenCard(string name)
    {
        var game = new TestGame(alice: new TestSeat(Deck: Lands), carol: new TestSeat());
        var first = game.Alice.Zones.Library.GetCards().First();
        game.Script(game.Alice).QueueFromRevealed(first);
        var bearer = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();
        return (game, bearer, (Card)first);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task TheCardGoesToItsOwnersHandWhenTheCreatureDies(string name)
    {
        var (game, bearer, hidden) = await WithAHiddenCard(name);
        using var _ = game;

        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        hidden.Zone.Should().Be(ZoneType.Hand);
        hidden.IsExiledFaceDown.Should().BeFalse();
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(hidden);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task ItLeavingForAnyZoneReturnsItAndAControllersHandIsNotTheOwners(string name)
    {
        var (game, bearer, hidden) = await WithAHiddenCard(name);
        using var _ = game;
        bearer.ChangeController(game.Bob);

        game.Leave(bearer, ZoneType.Exile);
        await game.ResolveAsync();

        hidden.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.GetCards().Should().Contain(hidden, "the card's owner is Alice, though Bob controlled the creature");
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
        game.Carol.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task ABlinkedCreatureReturnsTheOldObjectsCardAndHidesItsOwnNewOne(string name)
    {
        var (game, bearer, hidden) = await WithAHiddenCard(name);
        using var _ = game;
        game.Script(game.Alice).QueueFromRevealed((revealed, _) => revealed[0]);

        game.Leave(bearer, ZoneType.Exile);
        game.Services.Zones.MoveCard(bearer, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        hidden.Zone.Should().Be(ZoneType.Hand, "the old object's trigger put its card into hand (CR 400.7)");
        var second = game.Alice.Zones.Exile.GetCards().OfType<Card>().Single(card => card.IsExiledFaceDown);
        second.Should().NotBeSameAs(hidden);
        bearer.ExiledBy(bearer.Ref).Should().ContainSingle().Which.Should().BeSameAs(second);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task ACardThatLeftExileEarlierIsNotReturned(string name)
    {
        var (game, bearer, hidden) = await WithAHiddenCard(name);
        using var _ = game;
        game.Services.Zones.MoveCard(hidden, ZoneType.Exile, ZoneType.Graveyard, game.Alice);

        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        hidden.Zone.Should().Be(ZoneType.Graveyard, "a card that left exile is a new object: not the one exiled");
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task LeavingBeforeItsOwnEntryTriggerResolvesReturnsNothingAndTheCardStaysHidden(string name)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: Lands));
        var first = game.Alice.Zones.Library.GetCards().First();
        game.Script(game.Alice).QueueFromRevealed(first);
        var bearer = (Permanent)game.Enter(game.Alice, name);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(bearer, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        ((Card)first).IsExiledFaceDown.Should().BeTrue("its leaving trigger resolved before the entry trigger exiled it");
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }
}
