using System.Reflection;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Coverage for <see cref="ImplementedCardNames"/> — the single source of
/// truth (shared by the runtime <c>EmbeddedCardRepository</c> and the
/// export CLI) for which printed names the engine actually implements.
/// </summary>
[Trait("Category", "Guard")]
public class ImplementedCardNamesTests
{
    [Fact]
    public void All_IncludesFactoryBackedNames()
    {
        ImplementedCardNames.All.Should().Contain("Dovin's Veto",
            "DovinsVetoFactory carries [CardName(\"Dovin's Veto\")]");
        ImplementedCardNames.All.Should().Contain("Path to Exile",
            "PathToExileFactory carries [CardName(\"Path to Exile\")]");
    }

    [Fact]
    public void NamedDispatchDoesNotIntroduceAnInlineCardRoute()
    {
        Ratchet.Working.Read("Majik.Core/CardData/NamedCardFactory.cs").Should().NotMatchRegex(
            @"\bname\s+switch\b|\bnew\s+(?:Creature|Land)\s*\(");
        Ratchet.Working.Read("Majik.Core/CardData/ImplementedCardNames.cs").Should().NotContain("InlineFallbackNames");
    }

    [Fact]
    public void Contains_FactoryBacked_True()
    {
        ImplementedCardNames.Contains("Forest").Should().BeTrue();
        ImplementedCardNames.Contains("Dovin's Veto").Should().BeTrue();
    }

    [Fact]
    public void Contains_UnknownOrEmpty_False()
    {
        ImplementedCardNames.Contains("Definitely Not A Real Card").Should().BeFalse();
        ImplementedCardNames.Contains("").Should().BeFalse();
        ImplementedCardNames.Contains(null!).Should().BeFalse();
    }

    /// <summary>
    /// PLAN 03 Slice 3 — fileless JSON cards. The ~118 deleted wrapper
    /// factories no longer carry a <c>[CardName]</c> attribute; their names now
    /// flow into <see cref="ImplementedCardNames.All"/> via the generator's
    /// <see cref="NamedCardFactory.GeneratedJsonCardNames"/>. Every fileless
    /// JSON name must therefore still report as implemented (zero regression).
    /// </summary>
    [Fact]
    public void All_IncludesEveryFilelessJsonCardName()
    {
        NamedCardFactory.GeneratedJsonCardNames.Should().NotBeEmpty(
            "Slice 3 deleted wrapper factories in favour of generated JSON arms");

        foreach (var name in NamedCardFactory.GeneratedJsonCardNames)
        {
            ImplementedCardNames.All.Should().Contain(name,
                $"the fileless JSON card \"{name}\" must remain implemented after its wrapper was deleted");

            ImplementedCardNames.FactoryBackedNames.Should().Contain(name);
        }
    }

    /// <summary>
    /// The implemented-name set is exactly the union of: the reflected
    /// <c>[CardName]</c> attribute names, the generated fileless JSON names,
    /// and the packed definitions. This pins the
    /// total so a future wrapper deletion that forgets to feed the JSON name
    /// in (or a generator regression) is caught.
    /// </summary>
    [Fact]
    public void All_Equals_Compiled_Json_And_Packed_Registration_Names()
    {
        var expected = new HashSet<string>(System.StringComparer.Ordinal);
        expected.UnionWith(NamedCardFactory.PackedNames);
        foreach (var type in GeneratedCardInventory.HandWrittenTypes)
        {
            foreach (var attr in type.GetCustomAttributes<CardNameAttribute>(inherit: false))
            {
                if (!string.IsNullOrWhiteSpace(attr.Name)) expected.Add(attr.Name);
            }
        }
        foreach (var n in NamedCardFactory.GeneratedJsonCardNames) expected.Add(n);

        // A set comparison: BeEquivalentTo on 10 000 names matched them one by
        // one and took seconds (#5245). The set holds no duplicate.
        var all = ImplementedCardNames.All;
        all.Except(expected).Should().BeEmpty("every implemented name has a registration");
        expected.Except(all).Should().BeEmpty("every registered name is implemented");
        all.Count.Should().Be(expected.Count);
    }
}
