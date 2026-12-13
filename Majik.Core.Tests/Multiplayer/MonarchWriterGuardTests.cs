using Majik.Core.Players;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using EngineGame = Majik.Core.Game.Game;

namespace Majik.Core.Tests.Multiplayer;

[Trait("Category", "Guard")]
public sealed class MonarchWriterGuardTests
{
    [Fact]
    public void AllChangesUseTheGamesSingleMonarchWriter()
    {
        Assert.True(typeof(EngineGame).GetProperty(nameof(EngineGame.Monarch))!.SetMethod!.IsPrivate);
        Assert.DoesNotContain(typeof(Player).GetMembers(), member =>
            member.Name is "Monarch" or "IsMonarch" or "IsTheMonarch");

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Majik.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var assignments = Directory.EnumerateFiles(Path.Combine(root.FullName, "Majik.Core", "Game"), "*.cs")
            .Select(File.ReadAllText)
            .Where(source => source.Contains(nameof(EngineGame.Monarch), StringComparison.Ordinal))
            .SelectMany(source => CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes())
            .OfType<AssignmentExpressionSyntax>()
            .Where(assignment => assignment.Left switch
            {
                IdentifierNameSyntax name => name.Identifier.ValueText == nameof(EngineGame.Monarch),
                MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText == nameof(EngineGame.Monarch),
                _ => false,
            });
        var writer = Assert.Single(assignments).FirstAncestorOrSelf<MethodDeclarationSyntax>();
        Assert.Equal("SetMonarch", writer?.Identifier.ValueText);
    }
}
