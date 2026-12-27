using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Tokens;

/// <summary>
/// CR 111.4 — a token whose maker states no name is named its subtypes plus "Token", and
/// <c>TokenFactory.TokenSpec</c> derives it. A maker can give another name only with <c>Named:</c>, or by building the
/// token itself; every such place is listed here with what states the name, and a new one fails.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TokenNameGuardTests
{
    private const string Factories = "Majik.Core/CardData/Factories/";

    // File, what it writes, and the card that prints the name ("" where no one card does: see the reason).
    private static readonly (string File, string Written, string Card, string Name)[] Listed =
    [
        (Factories + "BonnyPallClearcutterFactory.cs", "Named: BeauName", "Bonny Pall, Clearcutter", "Beau"),
        (Factories + "KariZevSkyshipRaiderFactory.cs", "Named: TokenName", "Kari Zev, Skyship Raider", "Ragavan"),
        (Factories + "MabelHeirToCragflameFactory.cs", "IsToken = true", "Mabel, Heir to Cragflame", "Cragflame"),
        (Factories + "OverlordOfTheHauntwoodsFactory.cs", "IsToken = true", "Overlord of the Hauntwoods", "Everywhere"),
        (Factories + "RoxanneStarfallSavantFactory.cs", "IsToken = true", "Roxanne, Starfall Savant", "Meteorite"),
        (Factories + "WeaponsManufacturingFactory.cs", "IsToken = true", "Weapons Manufacturing", "Munitions"),
        // "a Mutavault token": the maker names it.
        (Factories + "MutableExplorerFactory.cs", "MarkAsToken()", "Mutable Explorer", "Mutavault"),
        // The builder's caller states the name it passes.
        ("Majik.Core/CardData/Definitions/CardDefRuntime.cs", "Named: blueprint.Name", "", ""),
        // A definition that carries a printed name.
        ("Majik.Core/CardText/Families/CreatureTokenEffectFamily.cs", "Named = name", "", ""),
        ("Majik.Core/Definitions/Effects/CreatureEffects.cs", "Named: named", "", ""),
        // A dungeon room prints it (CR 309.4b).
        ("Majik.Core/Dungeons/DungeonCatalog.cs", "Named: \"The Atropal\"", "", ""),
        // The method itself.
        ("Majik.Core/Cards/Permanent.cs", "MarkAsToken()", "", ""),
        ("Majik.Core/Cards/Permanent.cs", "IsToken = true", "", ""),
        // CR 707.2 (a copy keeps the copied name), CR 111.10 (a predefined token's stated name), and the factory's own
        // token objects, whose names come from the spec or from UnstatedName.
        ("Majik.Core/Tokens/TokenFactory.cs", "Named: values.Name", "", ""),
        ("Majik.Core/Tokens/TokenFactory.cs", "Named = \"Token\"", "", ""),
        ("Majik.Core/Tokens/TokenFactory.cs", "Named: token.StatedName", "", ""),
        ("Majik.Core/Tokens/TokenFactory.cs", "IsToken = true", "", ""),
    ];

    private static readonly Regex Names = new(
        @"(?<!string\? )\bNamed(?:: | = )(?:\$?""[^""]*""|[\w.]+)|\bIsToken = true|\bMarkAsToken\(\)"
        // A name handed to the spec any other way.
        + @"|\bTokenSpec\s*\(\s*(?:Name\s*:|\$?""|\w*Name\b|\w+\.ToString\(\))[^,\n]*", RegexOptions.Compiled);

    [Fact]
    public void EveryNameAMakerGivesATokenIsStatedByWhatMakesIt()
    {
        var tree = Ratchet.Working;
        var written = tree.Sources(["Majik.Core"], ".cs")
            .SelectMany(file => Names.Matches(file.Text).Select(m => (file.Path, m.Value)))
            // A field or constant called Named is no token name.
            .Where(found => !(found.Path.EndsWith("EntersTappedFamily.cs", StringComparison.Ordinal)))
            // GeneratedSourceReviewGuardTests checks these names against the exact printed creation.
            .Where(found => !found.Path.StartsWith("Majik.Core/CardData/Defined/Generated/", StringComparison.Ordinal)
                || !found.Value.StartsWith("Named = \"", StringComparison.Ordinal))
            .Distinct().ToList();

        written.Except(Listed.Select(l => (l.File, l.Written))).Should().BeEmpty(
            "a token is named by its subtypes unless its maker states a name (CR 111.4): leave the name out, "
            + "or list the printed name here");
        Listed.Select(l => (l.File, l.Written)).Except(written).Should().BeEmpty("a site that is gone leaves the list");
    }

    [Fact]
    public void EveryListedNameIsPrintedOnItsCard() =>
        Listed.Where(l => l.Card.Length > 0
                && EmbeddedCardRepository.Shared.GetByName(l.Card)?.OracleText?.Contains(l.Name, StringComparison.Ordinal) != true)
            .Should().BeEmpty();
}
