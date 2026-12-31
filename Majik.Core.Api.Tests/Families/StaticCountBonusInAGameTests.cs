using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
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
[PlaysFamily(StaticCountBonusFamily.FamilyName)]
public sealed class StaticCountBonusInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(StaticCountBonusFamily.FamilyName);

    public static IPlaysLine LineGame => new CardLineGame(CountedSizeGame.PlayBonus);

    public static TheoryData<string> Cards() => Family.Cards();

    private const string EnchantOwn = "Enchant " + ControllerAuraClauseInAGameTests.Own;

    /// <summary>A card is played when its definition holds the family's ability; an Aura also needs an enchant line
    /// <see cref="CastAura"/> plays: any creature, or a creature you control.</summary>
    public static bool Plays(CardEntity card, PrintedLine line) =>
        (!card.TypeLine.Contains("Aura", StringComparison.Ordinal) || PrintedLines.Of(card).Any(IsEnchant))
        && NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face]
        && Family.Read(card, line) is { } reading
        && Family.Define(reading) is { Count: 1 } defined
        && face.Abilities.Contains(defined[0]);

    private static bool IsEnchant(PrintedLine printed) => printed.Text is EnchantCreatureFamily.Keyword or EnchantOwn;

    /// <summary>A generated Aura with a counted bonus: its enchant line is played by <see cref="CastAura"/>.</summary>
    internal static bool Enchants(CardEntity card) => card.TypeLine.Contains("Aura", StringComparison.Ordinal)
        && NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        && PrintedLines.Of(card).Any(IsEnchant)
        && PrintedLines.Of(card).Any(line => Family.Read(card, line) is not null);

    // CR 303.4a, 702.5a: the Aura is cast on a creature its enchant line names, no land, and enters attached to it.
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
        var ownOnly = PrintedLines.Of(row).Any(line => line.Text == EnchantOwn);
        Assert.Equal(ownOnly ? 1 : 2, offered.Count);
        Assert.Contains(mine, offered);
        Assert.Equal(!ownOnly, offered.Contains(theirs));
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

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryCard_CountsWhatItPrints(string name) => CountedSizeGame.PlayBonus(name, Family.LinesOf(name));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePartyBonusGameRejectsAnAbsentBonusOrTheWrongRecipient(bool remove)
    {
        const string name = "Ravager's Mace";
        var lines = Family.LinesOf(name);
        await CountedSizeGame.PlayBonus(name, lines);
        using var altered = DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != name) return definition;
            var face = Assert.Single(definition.Faces);
            var bonus = Assert.Single(face.Abilities.OfType<AbilityDef.Static>());
            var abilities = face.Abilities.Where(ability => ability != bonus);
            if (!remove)
                abilities = abilities.Append(new AbilityDef.Static(
                    new ContinuousEffectDef(Selector.Source, bonus.Effect.Parts, bonus.Effect.Duration)));
            return new CardDefinition(name, definition.Layout, Seq.Of(new FaceDef(face.Printed, Seq.Of(abilities.ToArray()), face.Spell)),
                definition.DefinitionKey);
        });
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => CountedSizeGame.PlayBonus(name, lines));
    }
}
