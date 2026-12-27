using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Game;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4137, for every entry of <see cref="SplitCards"/>: a split card outside
/// the stack has both halves' names, "Wear // Tear" (CR 709.4a), and shows
/// both halves' mana costs, "{1}{R} // {W}"; its mana value is their total
/// (CR 709.4b). Real games with the deck-built card, whichever factory
/// built it (the left half's or the combined name's).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("Names, printed mana costs, mana values and colours in zones outside the stack.")]
public sealed class SplitCardNameAndCostOutsideTheStackTests
{
    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var spec in SplitCards.All) data.Add(spec.Name);
        return data;
    }

    [Fact]
    public void ExpansionAndExplosion_ReadBothFacesInHand()
    {
        const string name = "Expansion // Explosion";
        var t = LiveTable.Create(new Seat(Hand: [name]), new Seat());
        using var facade = t.Facade;
        var card = (Card)t.In(t.Alice, ZoneType.Hand, name);
        var spec = SplitCards.For(card);

        spec.Should().NotBeNull();
        spec!.Left.Name.Should().Be("Expansion");
        spec.Left.Type.Should().Be(CardType.Instant);
        spec.Left.Cost.HybridPips.Should().HaveCount(2);
        spec.Right.Name.Should().Be("Explosion");
        spec.Right.Type.Should().Be(CardType.Instant);
        spec.Right.ManaCost.Should().Be("{X}{U}{U}{R}{R}");
        CardNames.Of(card).Should().Equal("Expansion", "Explosion");
        card.ManaCostValue.TotalValue.Should().Be(6);
        CardColors.GetColors(card).Should().BeEquivalentTo(new[] { ManaColor.Blue, ManaColor.Red });
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void InHandAndGraveyard_TheCardHasBothNamesAndBothCosts(string name)
    {
        var spec = SplitCards.Named(name)!;
        var t = LiveTable.Create(new Seat(Hand: [name], Graveyard: [name], Library: [name, name]), new Seat());
        using var facade = t.Facade;
        var inHand = t.In(t.Alice, ZoneType.Hand, name);
        var inGraveyard = t.In(t.Alice, ZoneType.Graveyard, name);
        var inLibrary = t.In(t.Alice, ZoneType.Library, name);
        var inExile = t.Alice.Zones.Library.GetCards().Single(c => c.Name == name && c != inLibrary);
        t.Alice.Game!.Services.Zones.MoveCard(inExile, ZoneType.Library, ZoneType.Exile);
        var me = facade.GetStateFor(t.Alice.Id)!.Players.Single(p => p.Id == t.Alice.Id);

        var expectedCost = NamedCardFactory.DeclaredDefinitionOf(name) is { HasSplitSpellFaces: true }
            ? $"{spec.Left.ManaCost} // {spec.Right.ManaCost}"
            : $"{spec.Left.Cost.ToBraceString()} // {spec.Right.Cost.ToBraceString()}";
        var expectedValue = spec.FusedCost.TotalValue;
        foreach (var (card, snap, where) in new[]
        {
            (inHand, me.Hand.Cards.Single(c => c.InstanceId == inHand.InstanceId), "in hand"),
            (inGraveyard, me.Graveyard.Cards.Single(c => c.InstanceId == inGraveyard.InstanceId), "in the graveyard"),
            (inLibrary, null, "in the library"),
            (inExile, me.Exile.Cards.Single(c => c.InstanceId == inExile.InstanceId), "in exile"),
        })
        {
            card.Name.Should().Be(name, $"{where} the engine names both halves (CR 709.4a)");
            CardNames.Of(card).Should().Equal(spec.Left.Name, spec.Right.Name);
            ((Card)card).ManaCostValue.TotalValue.Should().Be(expectedValue);
            CardColors.GetColors(card).Should().BeEquivalentTo(CardColors.OfManaCost(spec.FusedCost.ToBraceString()));
            SplitCards.For(card).Should().BeSameAs(spec);
            if (snap is null) continue;
            snap.Name.Should().Be(name, $"{where} the snapshot names both halves (CR 709.4a)");
            snap.ManaCost.Should().Be(expectedCost, $"{where} the snapshot shows both halves' costs (CR 709.4a)");
            snap.ManaValue.Should().Be(expectedValue, $"{where} the mana value is both halves' total (CR 709.4b)");
        }
    }
}
