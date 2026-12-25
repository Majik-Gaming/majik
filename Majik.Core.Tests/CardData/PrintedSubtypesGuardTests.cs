using System.IO.Compression;
using System.Text.Json;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #4128 guard — every subtype printed in the embedded card pool (CR 205.3)
/// must parse to a <see cref="CardSubtype"/>. A card whose subtype list is
/// silently shorter than its printed type line (Badgermole Cub losing Mole)
/// is invisible to "choose a creature type" effects and to every subtype
/// filter. When a new card pool adds a subtype, append it to the enum.
/// </summary>
[Trait("Category", "Guard")]
public class PrintedSubtypesGuardTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("999999")]
    [InlineData("-1")]
    [InlineData("Elf,Goblin")]
    [InlineData("Elf, Goblin")]
    public void OnlyOneNamedSubtypeCanBeChosen(string input)
    {
        Assert.False(SubtypeNames.TryParse(input, out _));
        Assert.Null(CreatureTypes.ToSubtype(input));
        Assert.False(new CreatureTypeOption(input).CarriedByCards);
    }

    [Fact]
    public void PrintedLabelsAndEnumNamesIdentifyTheSameSubtype()
    {
        foreach (var subtype in Enum.GetValues<CardSubtype>())
        {
            Assert.Equal(subtype, CreatureTypes.ToSubtype(subtype.ToString()));
            Assert.Equal(subtype, CreatureTypes.ToSubtype(SubtypeNames.Printed(subtype)));
        }
        Assert.Equal(CardSubtype.Urzas, CreatureTypes.ToSubtype("URZA’S"));
    }

    private static IEnumerable<string> TypeLines()
    {
        var asm = typeof(EmbeddedCardRepository).Assembly;
        using var res = asm.GetManifestResourceStream("Majik.Core.CardData.Embedded.modern-cards.json.gz")!;
        using var gz = new GZipStream(res, CompressionMode.Decompress);
        using var doc = JsonDocument.Parse(gz);
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (row.TryGetProperty("typeLine", out var tl) && tl.ValueKind == JsonValueKind.String)
                yield return tl.GetString()!;
        }
    }

    [Fact]
    public void EveryPrintedSubtypeWordParsesToASubtype()
    {
        var dropped = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var checkedWords = 0;
        foreach (var line in TypeLines())
        {
            // A multi-faced line is "Front // Back"; each face is "types — subtypes".
            foreach (var face in line.Split(" // "))
            {
                var parts = face.Split(new[] { " — ", " - " }, 2, StringSplitOptions.None);
                if (parts.Length < 2) continue;
                var words = CreatureTypes.Subtypes(parts[1]).ToList();
                var parsed = TypeLineParser.Parse(face).Subtypes;
                foreach (var w in words)
                {
                    checkedWords++;
                    var name = w.Replace("'", "").Replace("’", "").Replace("-", "").Replace(" ", "");
                    if (!Enum.TryParse<CardSubtype>(name, ignoreCase: true, out var st) || !parsed.Contains(st)
                        || SubtypeNames.Printed(st) != w)
                        dropped[w] = dropped.GetValueOrDefault(w) + 1;
                }
                parsed.Count.Should().Be(words.Count, $"every subtype of \"{face}\" must be kept");
            }
        }

        checkedWords.Should().BeGreaterThan(10_000, "the embedded pool was read");
        dropped.Should().BeEmpty("printed subtypes that do not round-trip exactly: {0}", string.Join(", ", dropped.Keys));
    }

    [Fact]
    public void EachSubtypeHasOneCategoryAndOnlyItsCardTypesCanPrintIt()
    {
        // CR 205.3g–q. Group shared types together so Kindred and Creature count as one category.
        (CardType[] Types, IReadOnlySet<CardSubtype> Members, int Expected)[] classes =
        [
            ([CardType.Artifact], ArtifactSubtypes.All, 24),
            ([CardType.Enchantment], SubtypeClasses.Enchantments, 13),
            ([CardType.Land], LandSubtypes.All, 17),
            ([CardType.Planeswalker], SubtypeClasses.Planeswalkers, 87),
            ([CardType.Instant, CardType.Sorcery], SubtypeClasses.Spells, 5),
            ([CardType.Creature, CardType.Kindred], SubtypeClasses.Creatures, 367),
            ([CardType.Battle], SubtypeClasses.Battles, 1),
        ];
        var owners = new Dictionary<CardSubtype, CardType[]>();
        foreach (var (types, members, expected) in classes)
        {
            Assert.Equal(expected, members.Count);
            foreach (var member in members)
                Assert.True(owners.TryAdd(member, types), $"{member} belongs to multiple subtype categories");
        }
        foreach (var type in Enum.GetValues<CardSubtype>())
            Assert.True(owners.ContainsKey(type) != SubtypeClasses.IsLegacy(type), $"Unclassified or obsolete subtype {type}");

        foreach (var line in TypeLines().Distinct())
        foreach (var face in line.Split(" // "))
        {
            var parsed = TypeLineParser.Parse(face);
            foreach (var subtype in parsed.Subtypes)
                Assert.True(owners.TryGetValue(subtype, out var allowed) && parsed.Types.Any(allowed.Contains),
                    $"{subtype} has no matching category on {face}");
        }
    }

    [Fact]
    public void TheBasicTypesAreAProperSubsetOfLandTypes()
    {
        BasicLandManaColors.Types.Should().Equal(CardSubtype.Plains, CardSubtype.Island, CardSubtype.Swamp,
            CardSubtype.Mountain, CardSubtype.Forest);
        BasicLandManaColors.Types.Select(t => BasicLandManaColors.Map[t]).Should().Equal("W", "U", "B", "R", "G");
        LandSubtypes.All.Should().BeEquivalentTo([.. BasicLandManaColors.Types, CardSubtype.Cave, CardSubtype.Desert,
            CardSubtype.Gate, CardSubtype.Lair, CardSubtype.Locus, CardSubtype.Mine, CardSubtype.Planet,
            CardSubtype.PowerPlant, CardSubtype.Sphere, CardSubtype.Tower, CardSubtype.Town, CardSubtype.Urzas]);
        Assert.Throws<ArgumentException>(() => Majik.Core.Layers.TypeChange.SetLandTypes(CardSubtype.Wastes));
    }

    [Fact]
    public void BadgerMole_IsTwoSubtypes()
    {
        TypeLineParser.Parse("Creature — Badger Mole").Subtypes
            .Should().Equal(CardSubtype.Badger, CardSubtype.Mole);
    }

    [Fact]
    public void TimeLord_IsOneSubtype()
    {
        TypeLineParser.Parse("Legendary Creature — Time Lord Doctor").Subtypes
            .Should().Equal(CardSubtype.TimeLord, CardSubtype.Doctor);
    }
}
