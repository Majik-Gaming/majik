using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Primitives;
using Majik.Core.Tests.Services;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Keywords;

[Trait("Category", "Guard")]
public sealed class PermanentActionGuardTests
{
    [Fact]
    public void ResolutionActionsCannotTakeAnUnidentifiedPermanent()
    {
        var actions = typeof(Fx).Assembly.GetTypes().Where(type =>
            type == typeof(Fx) || type.Namespace == typeof(ConniveAction).Namespace &&
                type.Name.EndsWith("Action", StringComparison.Ordinal));
        var failures = actions.SelectMany(type => type.GetMethods(
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(method => (method.IsPublic || method.IsAssembly) &&
                !method.IsDefined(typeof(CompilerGeneratedAttribute)) && !ImmediateOperation(method))
            .Where(method => method.GetParameters().Any(p => typeof(ICard).IsAssignableFrom(p.ParameterType))
                && !method.GetParameters().Any(p => p.ParameterType == typeof(ObjectRef) && !p.IsOptional))
            .Select(method => $"{method.DeclaringType!.Name}.{method}").ToList();
        Assert.Empty(failures);
    }

    // CR 400.7. Exert is a declaration or cost. Earthbend uses a rechecked land target.
    // These Fx primitives receive a current selection, a cost object or a source of information.
    // They do not resolve an earlier permanent's own keyword action.
    private static bool ImmediateOperation(MethodInfo method) =>
        method.DeclaringType == typeof(ExertAction) && method.Name == nameof(ExertAction.Exert) ||
        method.DeclaringType == typeof(EarthbendAction) && method.Name == nameof(EarthbendAction.Apply) ||
        method.DeclaringType == typeof(Fx) && method.Name is
            nameof(Fx.DealDividedDamageAnyAsync) or nameof(Fx.ReturnFromGraveyardToBattlefield) or
            nameof(Fx.ReturnFromGraveyardToBattlefieldAsync) or nameof(Fx.ReturnFromGraveyardToHand) or
            nameof(Fx.DealDamageAny) or nameof(Fx.Fight) or nameof(Fx.DiscardCard) or nameof(Fx.ControllerDraws) or
            nameof(Fx.MoveToGraveyard) or nameof(Fx.MoveToGraveyardAsync) or nameof(Fx.MoveToExile) or
            nameof(Fx.MoveToExileAsync) or nameof(Fx.BounceToHand) or nameof(Fx.BounceToHandAsync) or
            nameof(Fx.MoveToLibraryAsync) or nameof(Fx.Sacrifice) or nameof(Fx.SacrificeAsync) or
            nameof(Fx.SacrificeIfYouControl) or nameof(Fx.SacrificeIfYouControlAsync) or
            nameof(Fx.RemoveCounter) or nameof(Fx.Tap) or nameof(Fx.Untap);

    [Fact]
    public void OnlyTheActionMayAskOrAnnounceIt()
    {
        var root = Path.Combine(ApnapOrderGuardTests.RepoRoot(), "Majik.Core");
        var failures = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (path.StartsWith("obj/") || path.StartsWith("bin/") ||
                path is "Decisions/ChannelAgent.cs" or "Decisions/AgentDecider.cs" or
                    "Keywords/ConniveAction.cs" or "Keywords/ExploreAction.cs" or "Keywords/AdaptAction.cs") continue;
            if (BypassesAction(File.ReadAllText(file))) failures.Add(path);
        }
        Assert.Empty(failures);
    }

    private static bool BypassesAction(string source)
    {
        if (!source.Contains("Explor") && !source.Contains("KeywordActionEvent")) return false;
        foreach (var node in CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes())
        {
            if (node is InvocationExpressionSyntax
                { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ChooseExploreKeepOnTopAsync" } chooser }
                && !chooser.Expression.ToString().EndsWith("BaselineAnswers", StringComparison.Ordinal)) return true;
            if (node is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Explore" } choice
                && choice.Expression.ToString().EndsWith("DecisionReason", StringComparison.Ordinal)) return true;
            if (node is not ObjectCreationExpressionSyntax creation) continue;
            var type = creation.Type.ToString().Split('.').Last();
            if (type == "CreatureExploredEvent") return true;
            if (type == "KeywordActionEvent" && creation.ArgumentList?.Arguments.FirstOrDefault() is { } action
                && action.ToString().Split('.').Last().Trim('"').ToLowerInvariant() is "connive" or "explore" or "adapt")
                return true;
        }
        return false;
    }

    [Theory]
    [InlineData("new KeywordActionEvent(KeywordActionFamilies.Connive, you, 1, [self])")]
    [InlineData("new KeywordActionEvent(\"explore\", you, 1, [self])")]
    [InlineData("new CreatureExploredEvent(self, you, top, false)")]
    [InlineData("new DecisionContext(DecisionReason.Explore)")]
    [InlineData("agent.ChooseExploreKeepOnTopAsync(game, self, top)")]
    public void DetectsCardLocalImplementations(string expression) =>
        Assert.True(BypassesAction($"class Card {{ void Resolve() {{ bus.Publish({expression}); }} }}"));
}
