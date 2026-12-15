using Majik.Core.CardText;
using Majik.Core.Layers;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #6145 - <c>ActivatedAbilityDef.Bind</c> names no family. The line an activated frame prints comes from the family that
/// defines it (<see cref="IAbilitySourceWriter.TryPrintAbility"/>, asked through <see cref="AbilitySource.PrintedLine(AbilityDef, out bool)"/>),
/// so a new activated family never edits this file: the per-family label lines of <c>Bind</c> conflicted in 7 of 8 pairs of
/// neighbouring commits. The check reads the syntax of the file, so it holds for a family that does not exist yet.
/// A family that defines an activated frame and prints no line fails the pool guard of <c>ReaderGuardTests</c>.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ActivatedFrameBindGuardTests
{
    private static string File => Path.Combine(Ratchet.RepoRoot(), "Majik.Core", "Definitions", "Frames", "ActivatedAbilityDef.cs");

    // The types of the families: the classes the frame must not name.
    private static readonly Lazy<IReadOnlySet<string>> FamilyTypes = new(() =>
        typeof(AbilityDef).Assembly.GetTypes()
            .Where(t => typeof(INodeFamily).IsAssignableFrom(t) || typeof(WholeLineFamily).IsAssignableFrom(t))
            .Select(t => t.Name.Split('`')[0]).ToHashSet(StringComparer.Ordinal));

    // The ids and names the families answer to.
    private static readonly Lazy<IReadOnlySet<string>> FamilyNames = new(() =>
        DefinitionGenerator.Readers.SelectMany(f => new[] { f.Id, f.Name, f.GetType().FullName! })
            .Concat(FamilyTypes.Value).ToHashSet(StringComparer.Ordinal));

    // The only right-hand sides the label line may be assigned from: the family's line, and the max speed grant over it.
    private static readonly string[] Sources =
    [
        "AbilitySource.PrintedLine(this,outlabelOnly)",
        "Keywords.SpeedRules.GrantedText(printedLine)??printedLine",
    ];

    [Fact]
    public void Bind_NamesNoFamily_AndTakesItsLineFromTheFamilyThatDefinesTheFrame()
    {
        var problems = Violations(System.IO.File.ReadAllText(File)).ToArray();

        Assert.True(problems.Length == 0,
            "ActivatedAbilityDef names no family: a family prints the line of the frame it defines (IAbilitySourceWriter.TryPrintAbility, "
            + "#6145), so a new family never edits Bind.\n" + string.Join("\n", problems));
    }

    [Theory]
    [InlineData("class C { void B() { if (printedLine is null && CardText.ArtifactSacrificeDrawFamily.PrintedLine(this) is { } l) printedLine = l; } }", "family")]
    [InlineData("class C { void B() { printedLine ??= Families.PumpUntilEndOfTurnFamily.Activation.Of(this)?.Render(); } }", "family")]
    [InlineData("class C { void B() { printedLine ??= Grammar.Engine.Start().Render(NodeKind.Ability, this); } }", "assigns")]
    [InlineData("class C { void B() { printedLine = \"a line\"; } }", "assigns")]
    [InlineData("class C { void B() { printedLine ??= AbilitySource.PrintedLine(this, out labelOnly); printedLine ??= Other(this); } }", "assigns")]
    [InlineData("class C { object B() => \"pay-and-tap-target\"; }", "family name")]
    public void ALineOfAFamily_OrAnotherSourceOfTheLine_InBind_IsFound(string source, string kind) =>
        Assert.Contains(Violations(source), problem => problem.Contains(kind, StringComparison.Ordinal));

    [Fact]
    public void TheLineFromTheFamily_AndTheMaxSpeedGrantOverIt_AreNotFound() =>
        Assert.Empty(Violations("""
            class C
            {
                void B()
                {
                    printedLine ??= AbilitySource.PrintedLine(this, out labelOnly);
                    if (MaxSpeed) printedLine = Keywords.SpeedRules.GrantedText(printedLine) ?? printedLine;
                }
            }
            """));

    private static IEnumerable<string> Violations(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            switch (node)
            {
                case IdentifierNameSyntax identifier when FamilyTypes.Value.Contains(identifier.Identifier.ValueText):
                    yield return $"{Line(node)}: names the family {identifier.Identifier.ValueText}";
                    break;
                case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression)
                    && FamilyNames.Value.Contains(literal.Token.ValueText):
                    yield return $"{Line(node)}: family name '{literal.Token.ValueText}'";
                    break;
                case AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.ValueText: "printedLine" } } assignment
                    when !Sources.Contains(string.Concat(assignment.Right.ToString().Where(c => !char.IsWhiteSpace(c)))):
                    yield return $"{Line(node)}: assigns printedLine from {assignment.Right}";
                    break;
            }
        }

        int Line(SyntaxNode node) => tree.GetLineSpan(node.Span).StartLinePosition.Line + 1;
    }
}
