using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The cards whose Equipment, Aura or group bonus has a live count (CR 109.5, 611.3a, 613.4c), each on a board that gains
/// and loses counted things, at two and four seats, with the source changing controller, copied and leaving.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(StaticCountBonusFamily))]
[PlaysFamily(StaticCountBonusFamily.FamilyName)]
public sealed class StaticCountBonusInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(StaticCountBonusFamily.FamilyName);

    public static IPlaysLine LineGame => new CardLineGame(CountedSizeGame.PlayBonus);

    public static TheoryData<string> Cards() => Family.Cards();

    /// <summary>A card is played when its definition holds the family's ability; an Aura also needs its plain "Enchant
    /// creature" line.</summary>
    public static bool Plays(CardEntity card, PrintedLine line) =>
        (!card.TypeLine.Contains("Aura", StringComparison.Ordinal)
            || PrintedLines.Of(card).Any(printed => printed.Text == EnchantCreatureFamily.Keyword))
        && NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face]
        && Family.Read(card, line) is { } reading
        && Family.Define(reading) is { Count: 1 } defined
        && face.Abilities.Contains(defined[0]);

    /// <summary>A generated Aura with a counted bonus: its enchant line is played by <see cref="CastAura"/>.</summary>
    internal static bool Enchants(CardEntity card) => card.TypeLine.Contains("Aura", StringComparison.Ordinal)
        && NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        && PrintedLines.Of(card).Any(line => line.Text == EnchantCreatureFamily.Keyword)
        && PrintedLines.Of(card).Any(line => Family.Read(card, line) is not null);

    // CR 303.4a, 702.5a: the Aura is cast on a creature of either controller, no land, and enters attached to it.
    internal static async Task CastAura(CardEntity row, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        var aura = (Permanent)game.Place(game.Alice, row.Name, ZoneType.Hand);
        var theirs = (Permanent)game.Place(game.Bob, "Hill Giant");
        var mine = (Permanent)game.Place(game.Alice, "Siege Mastodon");
        game.Place(game.Alice, "Forest");
        KeywordLines.Give(game, game.Alice, KeywordLines.Mana(row.ManaCost));
        var offered = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, mine));
        Assert.Equal(2, offered.Count);
        Assert.Contains(mine, offered);
        Assert.Contains(theirs, offered);
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        Assert.Same(mine, aura.AttachedTo);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryAura_IsCastOnACreature(int seats)
    {
        foreach (var row in Family.PlayedCards().Select(EmbeddedCardRepository.Shared.GetByName).OfType<CardEntity>().Where(Enchants))
            await CastAura(row, seats);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public Task EveryCard_CountsWhatItPrints(string name) => CountedSizeGame.PlayBonus(name, Family.LinesOf(name));
}
