
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Codemod.Rewrites;

/// <summary>#6374. Use the assignment amount for combat forecasts and threat
/// estimates. Preserve characteristic and material reads, including P+T in mixed forecasts.</summary>
public sealed class CombatDamageAmount : Rewrite
{
    public override string Name => "combat-damage-amount";

    public override string Description => "use the combat assignment amount in audited readers (#6374)";

    public override bool MayApplyTo(string text) =>
        text.Contains("GetEffectivePower", StringComparison.Ordinal) || text.Contains(".Power", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        foreach (var access in file.Root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            var method = access.FirstAncestorOrSelf<MethodDeclarationSyntax>();
            var type = method?.FirstAncestorOrSelf<TypeDeclarationSyntax>();
            if (method is null || type is null || !Audited(type.Identifier.ValueText, method.Identifier.ValueText)) continue;

            if (access.Name.Identifier.ValueText == "GetEffectivePower"
                && access.Parent is InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0 } call)
            {
                if (call.Parent is BinaryExpressionSyntax sum && sum.IsKind(SyntaxKind.AddExpression)
                    && sum.Left == call && sum.Right is InvocationExpressionSyntax
                    { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetEffectiveToughness" } })
                {
                    file.Skipped(call, "material score uses both characteristics");
                    continue;
                }

                file.Rewritten(call, "combat assignment amount", FileContext.Replace(access.Name, "CombatDamagePower"));
            }
            else if (access.Name.Identifier.ValueText == "Power"
                && (type.Identifier.ValueText != "ActivatedAbilityPolicy"
                    || access.Parent is BinaryExpressionSyntax comparison && comparison.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                    && comparison.Right is LiteralExpressionSyntax { Token.ValueText: "3" }))
            {
                file.Rewritten(access, "combat assignment amount", FileContext.Replace(access.Name, "CombatDamagePower()"));
            }
        }
    }

    private static bool Audited(string type, string method) => type switch
    {
        "HeuristicBotAgent" => method is "SequencingBonus" or "Score" or "PickCreatureTarget" or "DeclareAttackersAsync"
            or "DefenderWinsTrade" or "ProposeBlocks" or "ThreatScore" or "CanSurvive" or "CanKill" or "PickGangBlock",
        "CombatSearch" => method is "FindBestAttackPlan" or "ProjectCombatGreedy" or "ProjectCombatWithAssignment",
        "CombatPolicy" => method is "GreedyBlocks" or "EmitDecision",
        "TableAttacks" => method == "DiesToReturn",
        "SearchAgent" => method == "BuildAttackerMoves",
        "ThreatRanker" => method == "Rank",
        "ActivatedAbilityPolicy" => method is "ProjectLoyaltyDelta" or "EffectDelta",
        "LibraryPickPolicy" => method is "BuildContext" or "ProbeOpponent",
        "TargetPolicy" => method is "SynthesizeDefaults" or "Worth" or "ScoreForEffect",
        _ => false,
    };
}
