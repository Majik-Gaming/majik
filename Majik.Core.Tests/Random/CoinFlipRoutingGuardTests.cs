using Majik.Core.Random;
using Majik.TestSupport;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Random;

[Trait("Category", "Guard")]
public sealed class CoinFlipRoutingGuardTests
{
    [Fact]
    public void OnlyTheCoinActionDrawsCoinFaces()
    {
        var tree = Ratchet.Working;
        var callers = tree.FilesContaining("Majik.Core", ".cs", nameof(GameRandom.FlipCoin))
            .SelectMany(path => CSharpSyntaxTree.ParseText(tree.Read(path)!).GetRoot().DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Where(call => call.Expression is MemberAccessExpressionSyntax
                    { Name.Identifier.ValueText: nameof(GameRandom.FlipCoin) })
                .Select(_ => path));

        Assert.Equal("Majik.Core/Effects/CoinFlipAction.cs", Assert.Single(callers));
    }
}
