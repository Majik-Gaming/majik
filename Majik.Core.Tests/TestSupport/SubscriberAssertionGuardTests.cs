using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.TestSupportGuards;

/// <summary>
/// An asserting subscriber hangs on a bus the harness watches. This reads one file at a time, so it
/// doesn't see: a bus a helper returns or that is a parameter, a property or assigned after its
/// declaration (<c>GameBuilder.BuildDetached()</c> included); a handler that asserts through a further
/// method, in another file or in a delegate variable; and a <c>throw</c> without an assertion. A
/// <c>TestGame</c>, its forks and a <c>GameFacade</c> need no guard: they report whatever is thrown.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SubscriberAssertionGuardTests
{
    [Fact]
    public void AssertingSubscribersUseACheckedBus()
    {
        var projects = Directory.EnumerateDirectories(Ratchet.RepoRoot(), "Majik.*.Tests*")
            .Select(Path.GetFileName).Append("Majik.TestSupport").OfType<string>().ToArray();
        var violations = Ratchet.Working.Sources(projects, ".cs")
            .Where(file => file.Text.Contains("EventBus", StringComparison.Ordinal)
                        && file.Text.Contains("Subscribe", StringComparison.Ordinal))
            .SelectMany(file => UncheckedSubscriptions(file.Text).Select(line => $"{file.Path}:{line}"))
            .ToArray();

        Assert.True(violations.Length == 0, "Use TestGame or TestBus.Create() for asserting subscribers:"
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Theory]
    [InlineData("var bus = new EventBus(); bus.Subscribe<Move>(_ => Assert.True(false));", true)]
    [InlineData("var bus = new EventBus(); bus.Subscribe<Move>(Check); void Check(Move _) => Assert.Fail();", true)]
    [InlineData("EventBus bus = new(); bus.SubscribeAll(_ => actual.Should().Be(expected));", true)]
    [InlineData("var bus = new EventBus(); bus.SubscribeObserver(_ => seen++);", false)]
    [InlineData("var bus = TestBus.Create(); bus.Subscribe<Move>(_ => Assert.True(false));", false)]
    public void ScanRecognizesTheSubscriberAndItsBus(string body, bool expectViolation) =>
        Assert.Equal(expectViolation, UncheckedSubscriptions($"class Test {{ void Run() {{ {body} }} }}").Any());

    private static IEnumerable<int> UncheckedSubscriptions(string source)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        var rawBuses = root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Where(IsRawBus)
            .ToLookup(declaration => declaration.Identifier.ValueText);
        foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax subscribe
                || subscribe.Name.Identifier.ValueText is not ("Subscribe" or "SubscribeAll" or "SubscribeObserver")
                || !call.ArgumentList.Arguments.Any(argument => Asserts(argument.Expression, call)))
                continue;
            var receiver = subscribe.Expression switch
            {
                IdentifierNameSyntax name => name.Identifier.ValueText,
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } member => member.Name.Identifier.ValueText,
                _ => "",
            };
            if (subscribe.Expression is ObjectCreationExpressionSyntax created && IsEventBus(created.Type)
                || rawBuses[receiver].Any(bus => InSameScope(bus, call)))
                yield return call.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        }
    }

    private static bool IsRawBus(VariableDeclaratorSyntax bus) =>
        bus.Initializer?.Value is ObjectCreationExpressionSyntax created && IsEventBus(created.Type)
        || bus.Initializer?.Value is ImplicitObjectCreationExpressionSyntax
            && bus.Parent is VariableDeclarationSyntax declaration && IsEventBus(declaration.Type);

    private static bool IsEventBus(TypeSyntax type) => type.GetLastToken().ValueText == "EventBus";

    private static bool Asserts(ExpressionSyntax handler, InvocationExpressionSyntax subscription)
    {
        if (ContainsAssertion(handler)) return true;
        var name = handler switch
        {
            SimpleNameSyntax method => method.Identifier.ValueText,
            MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } method => method.Name.Identifier.ValueText,
            _ => null,
        };
        if (name is null) return false;

        var enclosingMethod = subscription.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
        if (enclosingMethod?.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
            .Any(local => local.Identifier.ValueText == name && ContainsAssertion(local)) == true) return true;

        var enclosingType = subscription.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
        return enclosingType?.Members.OfType<MethodDeclarationSyntax>()
            .Any(method => method.Identifier.ValueText == name && ContainsAssertion(method)) == true;
    }

    private static bool ContainsAssertion(SyntaxNode handler) =>
        handler.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(IsAssertion);

    private static bool IsAssertion(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax member
        && (member.Expression.GetLastToken().ValueText == "Assert" || member.Name.Identifier.ValueText == "Should");

    private static bool InSameScope(VariableDeclaratorSyntax bus, InvocationExpressionSyntax call)
    {
        var scope = bus.Ancestors().FirstOrDefault(node => node is BaseMethodDeclarationSyntax or TypeDeclarationSyntax);
        return call.Ancestors().Contains(scope);
    }
}
