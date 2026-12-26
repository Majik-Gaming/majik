using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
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
    private static readonly EquippedCreatureGetsFamily Bonus = new();
    private static readonly StaticBonusFamily BonusWithKeywords = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Plays(CardEntity card, PrintedLine line) => line.Number == 1
        && (card.Name == TangleweaveArmorInAGameTests.Armor
            || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null && EquippedStats(card) is not null);

    // Tangleweave Armor's Germ lives by its commander's mana value, so its own class seats that game.
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => name == TangleweaveArmorInAGameTests.Armor
        ? TangleweaveArmorInAGameTests.CastAndReequip()
        : ACastLivingWeaponIsOnItsGerm(name));

    public static TheoryData<string> Cards() => [.. FamilyRegistry.LineFamily("living-weapon").PlayedCards()
        .Where(name => name != TangleweaveArmorInAGameTests.Armor)];

    [Theory]
    [MemberData(nameof(Cards))]
    public static async Task ACastLivingWeaponIsOnItsGerm(string name)
    {
        using var game = Table.New();
        var you = Table.Of(game).You;
        game.SetTurn(you);
        var weapon = (Permanent)game.Place(you, name, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        game.AddMana(you, row.ManaCost!);

        (await game.CastAsync(you, weapon)).Should().BeTrue();
        await game.ResolveAsync();

        var germ = moves.Where(move => move.ToZone == ZoneType.Battlefield).Select(move => move.Card).OfType<Creature>()
            .Single(card => card.IsToken);
        germ.HasSubtype(CardSubtype.Germ).Should().BeTrue();
        weapon.AttachedTo.Should().BeSameAs(germ);
        (germ.GetEffectivePower(), germ.GetEffectiveToughness()).Should().Be(EquippedStats(row)!.Value);
    }

    private static (int Power, int Toughness)? EquippedStats(CardEntity card)
    {
        foreach (var line in PrintedLines.Of(card))
        {
            if (Bonus.Read(card, line) is { } plain)
                return EquippedCreatureGetsLinesInAGameTests.Change(plain.Parameters);
            if (BonusWithKeywords.Read(card, line) is { } withKeywords
                && StaticBonusFamily.Parse(withKeywords.Parameters) is { Equipment: true, Change: { } change })
                return change;
        }
        return null;
    }
}
