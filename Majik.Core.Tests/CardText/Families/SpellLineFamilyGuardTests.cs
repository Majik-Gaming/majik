using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>A new spell paragraph is read by the shared frame (<see cref="SpellLineFamily"/>), never by a family with a card
/// check, a citation and a writer of its own. The families outside it, and the ones that ask whether a card is an instant or
/// sorcery of one line, are the ones on main and can only become fewer.</summary>
[Trait("Category", "Guard")]
public sealed partial class SpellLineFamilyGuardTests
{
    private const string Families = "Majik.Core/CardText/Families";

    [GeneratedRegex(@"\boverride\s+[\w.]*SpellDef\?\s+DefineSpell\s*\(")]
    private static partial Regex DefinesASpell();

    [GeneratedRegex(@"\bclass\s+(?<name>\w+)")]
    private static partial Regex ClassName();

    [GeneratedRegex(@"\bIsInstantOrSorcery\s*\(")]
    private static partial Regex AsksForOneLine();

    [Fact]
    public void ANewSpellFamily_DerivesFromTheSharedFrame()
    {
        if (Ratchet.Base is not { } main) return;
        var now = Outside(DefinitionGenerator.Readers.Select(family => family.GetType()));
        now.Should().NotBeEmpty("a guard over no family proves nothing");
        var before = main.Files(Families).Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .Select(path => main.Read(path) ?? "").Where(text => DefinesASpell().IsMatch(text))
            .SelectMany(text => ClassName().Matches(text)).Select(match => match.Groups["name"].Value)
            .Distinct(StringComparer.Ordinal).ToDictionary(name => name, _ => 1, StringComparer.Ordinal);

        Ratchet.Compare("spell-families-outside-the-frame", now, before, [])
            .Should().BeEmpty($"a spell paragraph is read by a family on {nameof(SpellLineFamily)}");
    }

    [Fact]
    public void TheOneLineCheckOfASpell_HasNoNewCaller() =>
        Ratchet.Rises("one-line-spell-checks", tree => tree.Files(Families)
                .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
                .Select(path => (Path: path, Count: AsksForOneLine().Count(tree.Read(path) ?? "")))
                .Where(file => file.Count > 0)
                .ToDictionary(file => file.Path, file => file.Count, StringComparer.Ordinal))
            .Should().BeEmpty($"{nameof(SpellLineFamily)} reads a paragraph beside the card's other lines");

    [Fact]
    public void AFamilyOutsideTheFrame_IsNamed_AndOneOnItIsNot() =>
        Outside([typeof(NewSpellFamily), typeof(TargetedRemovalSpellFamily), typeof(CyclingFamily)]).Keys
            .Should().Equal(nameof(NewSpellFamily));

    private sealed class NewSpellFamily() : WholeLineFamily("zz-new-spell")
    {
        protected override string? PrintLine(LineReading reading) => null;

        public override SpellDef? DefineSpell(LineReading reading) => null;
    }

    // The type that defines the spell, by the member itself, so an intermediate class hides nothing.
    private static Dictionary<string, int> Outside(IEnumerable<Type> families) =>
        families.Select(type => type.GetMethod(nameof(WholeLineFamily.DefineSpell), BindingFlags.Public | BindingFlags.Instance)!
                .DeclaringType!)
            // The modal frame reads no instruction of its own: each mode is read by the families of one-paragraph spells.
            .Where(type => type != typeof(WholeLineFamily) && type != typeof(SpellLineFamily) && type != typeof(ModalSpellFamily))
            .Select(type => type.Name).Distinct(StringComparer.Ordinal).ToDictionary(name => name, _ => 1, StringComparer.Ordinal);
}
