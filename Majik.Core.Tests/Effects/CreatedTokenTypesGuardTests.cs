using FluentAssertions;
using Majik.Core.Tests.Helpers;
using Majik.TestSupport;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Effects;

[Trait("Category", "Guard")]
public sealed class CreatedTokenTypesGuardTests
{
    [Fact]
    public void ATokenGetsItsTypesBeforeItEnters()
    {
        var offenders = Ratchet.Working.Files("Majik.Core")
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => AddsTypeAfterCreation(Ratchet.Working.Read(path) ?? ""));
        offenders.Should().BeEmpty("CR 111.3: put the token's printed types in the spec before creation");
    }

    [Theory]
    [InlineData("var token = TokenFactory.CreateOnBattlefield(spec, creator); token.AddCardType(type);", true)]
    [InlineData("var tokens = await TokenFactory.CreateOnBattlefieldAsync(spec, creator, count, ctx); foreach (var token in tokens) token.AddCardType(type);", true)]
    [InlineData("var tokens = await TokenFactory.CreateEntrantsAsync(spec, creator, ctx).ConfigureAwait(false); tokens[0].AddCardType(type);", true)]
    [InlineData("var token = CreateOnBattlefield(spec, controller, zones); token.AddCardType(type);", true)]
    [InlineData("var made = await TokenFactory.CreateEntrantsAsync(spec, creator, ctx); foreach (var token in made.Entrants) token.AddCardType(type);", true)]
    [InlineData("var permanent = CreateCard(row); permanent.AddCardType(type);", false)]
    [InlineData("var permanent = new Creature(); permanent.AddCardType(type);", false)]
    public void FindsTypesAddedToMintedTokens(string body, bool rejected) =>
        AddsTypeAfterCreation("class Test { async Task Cast() { " + body + " } }").Should().Be(rejected);

    private static bool AddsTypeAfterCreation(string text)
    {
        if (!text.Contains("AddCardType", StringComparison.Ordinal)) return false;
        var tree = CSharpSyntaxTree.ParseText(text).GetRoot();
        foreach (var member in tree.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            if (member.Name.Identifier.ValueText != "AddCardType" || member.Parent is not InvocationExpressionSyntax) continue;
            if (Created(member.Expression)) return true;
        }
        return false;
    }

    private static bool Created(ExpressionSyntax expression) => expression switch
    {
        AwaitExpressionSyntax awaiter => Created(awaiter.Expression),
        ElementAccessExpressionSyntax element => Created(element.Expression),
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member }
            when member.Name.Identifier.ValueText is "ConfigureAwait" or "First" or "Single" =>
            Created(member.Expression),
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } =>
            member.Name.Identifier.ValueText.StartsWith("Create", StringComparison.Ordinal)
            && member.Expression.ToString().Split('.')[^1] is "TokenFactory" or "EntersAttacking",
        // A call from inside TokenFactory names no class.
        InvocationExpressionSyntax { Expression: IdentifierNameSyntax method } =>
            method.Identifier.ValueText.StartsWith("CreateOnBattlefield", StringComparison.Ordinal)
            || method.Identifier.ValueText.StartsWith("CreateEntrants", StringComparison.Ordinal)
            || method.Identifier.ValueText.StartsWith("CreateCopies", StringComparison.Ordinal),
        MemberAccessExpressionSyntax member => Created(member.Expression),
        ParenthesizedExpressionSyntax inner => Created(inner.Expression),
        IdentifierNameSyntax id => SyntaxScope.Bind(id) switch
        {
            VariableDeclaratorSyntax { Initializer.Value: { } value } when value.SpanStart < id.SpanStart => Created(value),
            ForEachStatementSyntax loop => Created(loop.Expression),
            _ => false,
        },
        _ => false,
    };
}
