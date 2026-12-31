using Majik.Core.Rules;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Rules;

[Trait("Category", "Guard")]
public sealed class SbaDiscoveryGuardTests
{
    private static readonly HashSet<string> Reads =
    [
        "ActiveAmong", "All", "Any", "By", "Candidates", "CanEnchant", "Cast", "Concat", "Contains", "Count", "Distinct",
        "FirstOrDefault", "GetEffectiveLoyalty", "GetEffectiveToughness", "GetZone", "GroupBy", "HasEffectiveSupertype",
        "HasGrantedIndestructible", "HasIndestructible", "HasLethalMarkedDamage", "HasStartAbility", "HasSubtype",
        "HasTakenLethalCombatDamage", "HasType", "HasUnresolvedAbility", "HasUnresolvedFrom", "IndexOf", "IsBeingAttacked",
        "IsCommander", "IsEffectivelyCreature", "IsLoyaltyDead", "IsProtectedFrom", "Join", "Of", "OrderBy",
        "OrderByDescending", "OwnerLeftItThere", "OwnerOf", "PlayersThisTurn", "Protector", "ReferenceEquals", "Select",
        "SelectMany", "Shared", "ShouldBeSacrificed", "Skip", "SkipLast", "ThenBy", "ToArray", "ToHashSet", "ToList",
        "ToLookup", "Where"
    ];

    [Fact]
    public void EveryRegisteredCheckAndItsHelpersOnlyReadAndCollect()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Majik.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var dir = Path.Combine(root.FullName, "Majik.Core", "Rules", "Sba", "Checks");
        var files = Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories);
        foreach (var check in StateBasedActions.DefaultChecks())
            Assert.Contains(Path.Combine(dir, check.GetType().Name + ".cs"), files);

        var trees = files.Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file)).ToArray();
        var violations = new List<string>();
        foreach (var tree in trees)
        {
            var nodes = tree.GetRoot().DescendantNodes().ToArray();
            var helpers = nodes.OfType<MethodDeclarationSyntax>().Select(method => method.Identifier.ValueText)
                .Concat(nodes.OfType<LocalFunctionStatementSyntax>().Select(method => method.Identifier.ValueText)).ToHashSet();
            foreach (var node in nodes)
            {
                if (node is AwaitExpressionSyntax
                    || node is AssignmentExpressionSyntax assignment && !Local(assignment.Left) && !InitializesNewObject(assignment)
                    || node is PostfixUnaryExpressionSyntax postfix && IncrementOrDecrement(postfix.Kind()) && !Local(postfix.Operand)
                    || node is PrefixUnaryExpressionSyntax prefix && IncrementOrDecrement(prefix.Kind()) && !Local(prefix.Operand)
                    || node is InvocationExpressionSyntax call && !ReadOrCollect(call, helpers))
                    violations.Add($"{Path.GetFileName(tree.FilePath)}:{tree.GetLineSpan(node.Span).StartLinePosition.Line + 1} {node}");
            }
        }
        Assert.True(violations.Count == 0, "CR 704.3 discovery may only read or collect proposals.\n" + string.Join('\n', violations));
    }

    private static bool ReadOrCollect(InvocationExpressionSyntax call, HashSet<string> helpers)
    {
        if (call.Expression is IdentifierNameSyntax name)
            return helpers.Contains(name.Identifier.ValueText) || Reads.Contains(name.Identifier.ValueText);
        if (call.Expression is MemberBindingExpressionSyntax conditional)
            return Reads.Contains(conditional.Name.Identifier.ValueText);
        if (call.Expression is not MemberAccessExpressionSyntax member) return false;
        return Reads.Contains(member.Name.Identifier.ValueText)
            || member.Name.Identifier.ValueText == "Add" && member.Expression.ToString() is "ctx" or "found" or "pairs" or "kept"
            || member.Name.Identifier.ValueText == "Add" && member.Expression is ParenthesizedExpressionSyntax
                { Expression: AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.ValueText: "starters" } } }
            || member.Expression.ToString() + "." + member.Name.Identifier.ValueText is
                "AttachmentLegalityCheck.FindAuraDeparture" or "LegendConflictOffer.For" or "LegendRuleCheck.RankToKeep"
                or "LegendRuleCheck.Question" or "CounterWording.Preference";
    }

    private static bool InitializesNewObject(AssignmentExpressionSyntax assignment) =>
        assignment.Parent is InitializerExpressionSyntax { Parent: BaseObjectCreationExpressionSyntax or WithExpressionSyntax }
        || assignment.Left is IdentifierNameSyntax name
        && assignment.Parent?.Parent?.Parent is ConstructorDeclarationSyntax { Parent: TypeDeclarationSyntax type }
        && type.Members.OfType<PropertyDeclarationSyntax>().Any(p => p.Identifier.ValueText == name.Identifier.ValueText);

    private static bool Local(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax name
        && name.Ancestors().FirstOrDefault(node => node is MethodDeclarationSyntax or LocalFunctionStatementSyntax)
            ?.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(variable =>
                variable.Identifier.ValueText == name.Identifier.ValueText) == true;

    private static bool IncrementOrDecrement(SyntaxKind kind) =>
        kind is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression
            or SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression;
}
