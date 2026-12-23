using FluentAssertions;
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
        card.Name is Batterskull or TangleweaveArmorInAGameTests.Armor && line.Number == 1;

    // Tangleweave Armor's Germ lives by its commander's mana value, so its own class seats that game.
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => name == Batterskull
        ? ACastLivingWeaponIsOnItsGerm(name)
        : TangleweaveArmorInAGameTests.CastAndReequip());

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
