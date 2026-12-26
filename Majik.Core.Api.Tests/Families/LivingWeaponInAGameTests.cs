using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Table = Majik.Core.Api.Tests.NodePilot.Table;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Living weapon in a game of each card built from a definition: the Equipment is cast, a Germ is made as it
/// enters and it is attached to that Germ (CR 702.92a).</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily("living-weapon")]
public sealed class LivingWeaponInAGameTests
{
    private const string Batterskull = "Batterskull";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Plays(CardEntity card, PrintedLine line) =>
        (card.Name is Batterskull or TangleweaveArmorInAGameTests.Armor || CountedGerms.ContainsKey(card.Name))
        && line.Number == 1;

    // A Germ with a counted bonus lives only if something is counted: what the board holds, and its size with that.
    internal static readonly IReadOnlyDictionary<string, (string[] Cards, ZoneType Zone, int Power, int Toughness)> CountedGerms =
        new Dictionary<string, (string[], ZoneType, int, int)>(StringComparer.Ordinal)
        {
            ["Bonehoard"] = (["Grizzly Bears", "Hill Giant"], ZoneType.Graveyard, 2, 2),
            ["Cranial Ram"] = (["Sol Ring"], ZoneType.Battlefield, 2, 1),   // itself and the Ring, and +1 toughness
        };

    // Tangleweave Armor's Germ lives by its commander's mana value, so its own class seats that game.
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => name == Batterskull
        ? ACastLivingWeaponIsOnItsGerm(name)
        : CountedGerms.ContainsKey(name) ? ACountedLivingWeaponIsOnItsGerm(name, 2)
        : TangleweaveArmorInAGameTests.CastAndReequip());

    [Theory]
    [InlineData("Bonehoard", 2)]
    [InlineData("Bonehoard", 4)]
    [InlineData("Cranial Ram", 2)]
    [InlineData("Cranial Ram", 4)]
    public static async Task ACountedLivingWeaponIsOnItsGerm(string name, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = Table.Of(game).You;
        game.SetTurn(you);
        var (cards, zone, power, toughness) = CountedGerms[name];
        foreach (var card in cards) game.Place(you, card, zone);
        var weapon = (Permanent)game.Place(you, name, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        KeywordLines.Give(game, you, KeywordLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));

        (await game.CastAsync(you, weapon)).Should().BeTrue();
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        var germ = moves.Where(move => move.ToZone == ZoneType.Battlefield).Select(move => move.Card).OfType<Creature>()
            .Single(card => card.IsToken);
        weapon.AttachedTo.Should().BeSameAs(germ);
        germ.Zone.Should().Be(ZoneType.Battlefield);
        (germ.GetEffectivePower(), germ.GetEffectiveToughness()).Should().Be((power, toughness));
    }

    [Theory]
    [InlineData(Batterskull)]
    public static async Task ACastLivingWeaponIsOnItsGerm(string name)
    {
        using var game = Table.New();
        var you = Table.Of(game).You;
        game.SetTurn(you);
        var weapon = (Permanent)game.Place(you, name, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(you, "5");

        (await game.CastAsync(you, weapon)).Should().BeTrue();
        await game.ResolveAsync();

        var germ = moves.Where(move => move.ToZone == ZoneType.Battlefield).Select(move => move.Card).OfType<Creature>()
            .Single(card => card.IsToken);
        germ.HasSubtype(CardSubtype.Germ).Should().BeTrue();
        weapon.AttachedTo.Should().BeSameAs(germ);
        (germ.GetEffectivePower(), germ.GetEffectiveToughness()).Should().Be((4, 4));
    }
}
