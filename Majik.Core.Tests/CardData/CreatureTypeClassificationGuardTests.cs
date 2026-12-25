using FluentAssertions;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #4128 — whether a subtype is a creature type has one source,
/// <see cref="CreatureTypes"/>, using CR 205.3m. Every
/// <see cref="CardSubtype"/> value is classified, and every "all creature
/// types" consumer reads the shared set.
/// </summary>
[Trait("Category", "Guard")]
public class CreatureTypeClassificationGuardTests
{
    [Fact]
    public void EveryCardSubtype_IsClassified()
    {
        Enum.GetValues<CardSubtype>().Where(st => !CreatureTypes.IsClassified(st)).Should().BeEmpty(
            "each CardSubtype must have a CR 205.3 category or a documented legacy reason");
    }

    [Fact]
    public void NonCreatureSubtypes_AreNotCreatureTypes_AndCreatureTypesAre()
    {
        foreach (var st in new[] { CardSubtype.Gideon, CardSubtype.Kaya, CardSubtype.Siege, CardSubtype.Room,
                     CardSubtype.Case, CardSubtype.Spacecraft, CardSubtype.Planet, CardSubtype.Forest,
                     CardSubtype.Aura, CardSubtype.Equipment, CardSubtype.Vehicle, CardSubtype.Lesson })
            CreatureTypes.IsCreatureType(st).Should().BeFalse(st.ToString());
        foreach (var st in new[] { CardSubtype.Badger, CardSubtype.Mole, CardSubtype.Elf, CardSubtype.Germ,
                     CardSubtype.Construct, CardSubtype.Thrull })
            CreatureTypes.IsCreatureType(st).Should().BeTrue(st.ToString());
    }

    [Fact]
    public void EveryCreatureType_ForAllCreatureTypesAndChangeling_IsTheSharedSet()
    {
        CreatureTypes.AllSubtypes.Select(SubtypeNames.Printed).Should().Equal(CreatureTypes.All);
        CreatureTypes.AllSubtypes.Should().OnlyContain(st => CreatureTypes.IsCreatureType(st));
        CreatureTypes.All.Where(n => CreatureTypes.ToSubtype(n) is null).Should().BeEmpty();
    }

    [Fact]
    public void NoHandWrittenCreatureTypeList_RemainsInCore()
    {
        // A predicate that lists planeswalker/land types by hand is a hand classification.
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Majik.Core"));
        Directory.Exists(root).Should().BeTrue();
        var offenders = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f => File.ReadAllText(f).Contains("CardSubtype.Ajani or CardSubtype.Ashiok"))
            .ToList();
        offenders.Should().BeEmpty("creature-ness comes from CreatureTypes.IsCreatureType, not a switch");
    }
}
