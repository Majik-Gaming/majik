using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

/// <summary>#6521 — "You have no maximum hand size." is a definition's frame (<c>NoMaximumHandSizeDef</c>). The one build
/// outside it, <c>DeckCardBuilder.AddNoMaximumHandSize</c>, serves the cards not yet built from a definition; it may be
/// deleted when that list is empty, and no other code may build the ability.</summary>
[Trait("Category", "Guard")]
public sealed class NoMaximumHandSizeAbilityGuardTests
{
    private const string FrameFile = "Majik.Core/Definitions/Frames/NoMaximumHandSizeDef.cs";

    private static readonly Regex Construction = new(@"\bnew\s+(?:Majik\.Core\.Rules\.)?NoMaximumHandSizeAbility\s*\(",
        RegexOptions.CultureInvariant);

    [Fact]
    public void NoNewCodeBuildsTheAbilityOutsideTheFrame()
    {
        Ratchet.Rises("no-maximum-hand-size-builds", Constructions).Should().BeEmpty(
            "a card gets the ability from NoMaximumHandSizeDef, written by its family (CR 402.2); the binder's text match "
            + "may only shrink to nothing");
    }

    [Fact]
    public void TheCountSeesAConstruction_AndNotAMentionInAComment()
    {
        Constructions(new Tree("Majik.Core/CardData/Factories/ZzFactory.cs", "p.AddAbility(new NoMaximumHandSizeAbility(p));"))
            .Should().ContainSingle().Which.Value.Should().Be(1);
        Constructions(new Tree("Majik.Core/CardData/Factories/ZzFactory.cs",
            "// new NoMaximumHandSizeAbility(p)\n/// see <see cref=\"NoMaximumHandSizeAbility\"/>")).Should().BeEmpty();
        Constructions(new Tree(FrameFile, "context.Add(new NoMaximumHandSizeAbility(card));")).Should().BeEmpty("the frame is the way");
    }

    private static IReadOnlyDictionary<string, int> Constructions(Ratchet.ITree tree) => tree
        .Sources(["Majik.Core"], ".cs")
        .Where(file => file.Path != FrameFile)
        .Select(file => (file.Path, Count: Construction.Matches(StripComments(file.Text)).Count))
        .Where(file => file.Count > 0)
        .ToDictionary(file => file.Path, file => file.Count);

    private static string StripComments(string code) => Regex.Replace(code, @"//[^\n]*|/\*.*?\*/", "", RegexOptions.Singleline);

    private sealed class Tree(string path, string text) : Ratchet.ITree
    {
        public string? Read(string file) => file == path ? text : null;
        public byte[] ReadBytes(string file) => throw new NotSupportedException();
        public IReadOnlyList<string> Files(string folder) => path.StartsWith(folder + "/", StringComparison.Ordinal) ? [path] : [];
    }
}
