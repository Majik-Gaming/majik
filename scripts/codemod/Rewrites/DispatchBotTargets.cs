using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Codemod.Rewrites;

/// <summary>Replaces the legacy target selection chains with their ordered list dispatch.</summary>
public sealed class DispatchBotTargets : Rewrite
{
    public override string Name => "dispatch-bot-targets";
    public override string Description => "Route the three legacy target selection chains through their policy lists";
    public override bool MayApplyTo(string text) => text.Contains("WardPricePolicy.Constrain", StringComparison.Ordinal)
        || text.Contains("GraveyardExileTargetPolicy.Pick", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        foreach (var method in file.Root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (method.Parent is not ClassDeclarationSyntax owner) continue;
            if (method.Identifier.ValueText == "ChooseTargetsAsync")
            {
                if (owner.Identifier.ValueText == "HeuristicBotAgent" && method.Body is { } engine)
                    Engine(file, engine);
                if (owner.Identifier.ValueText == "BotPlayerAgent"
                    && method.ExpressionBody?.Expression is InvocationExpressionSyntax call
                    && call.ArgumentList.Arguments.FirstOrDefault()?.Expression is ParenthesizedLambdaExpressionSyntax { Body: BlockSyntax client })
                    Client(file, client);
            }
            if (owner.Identifier.ValueText == "TargetPolicy" && method.Identifier.ValueText == "Pick" && method.Body is { } strategy)
                Strategy(file, strategy);
        }
    }

    private static void Engine(FileContext file, BlockSyntax body)
    {
        if (body.Statements.FirstOrDefault() is not { } start || !Has(start, "WardPricePolicy.Constrain")) return;
        var original = body.Statements.Skip(1).TakeWhile(statement => statement is IfStatementSyntax).ToArray();
        var post = body.Statements.OfType<IfStatementSyntax>().FirstOrDefault(statement =>
            Has(statement.Condition, "AttackRewardPolicy.HostForCast"));
        if (post is null || original.Length == 0 || !Known(original.Select(statement => ((IfStatementSyntax)statement).Condition),
            "request.CountIsX", "GoadTargetPolicy.Pick", "TokenCopyPolicy.Pick", "TokensForExiledCreatures",
            "SpellCopyPolicy.Choose", "AttackRewardPolicy.HostForEquip", "DividedDamagePolicy.Pick",
            "CreatureSacrificeActivationPolicy.TryAim", "NamedCounterTargetPolicy.Pick", "AttackReselectionPolicy.TryAim",
            "RequiredTargetsPolicy.ChooseForOpponent", "FightPolicy.Pick", "CastJudge.ChooseSecondRemovalTarget",
            "GraveyardExileTargetPolicy.Pick", "OptionalOtherPermanentTargetPolicy.Pick", "ShuffleTargetPolicy.Pick",
            "HandRedrawPolicy.Pick", "request.CopyRetarget", "DescribeBorrowedTarget"))
        {
            file.Skipped(start, "legacy target chain has an unexpected shape");
            return;
        }
        Replace(file, start, """
                request = TargetChoice.Prepare(ctx, request, _sacrificedByActivation);
                if (TargetChoice.First(CoreBotPolicies.TargetChoiceList.Engine, ctx, ctx.Self, request, ref _aim) is { } picks)
                    return Task.FromResult(picks);
        """);
        foreach (var statement in original) Replace(file, statement, "");
        Replace(file, post, "");
    }

    private static void Client(FileContext file, BlockSyntax body)
    {
        if (body.Statements.FirstOrDefault() is not { } start || !Has(start, "WardPricePolicy.Constrain")) return;
        if (!Known(body.Statements.Skip(1),
            "RequiredTargetsPolicy.ChooseForOpponent", "FightPolicy.Pick", "CastJudge.ChooseSecondRemovalTarget",
            "asked.CountIsX", "AttackReselectionPolicy.TryAim", "CreatureSacrificeActivationPolicy.TryAim",
            "_aim = null", "return aimed"))
        {
            file.Skipped(start, "legacy client target chain has an unexpected shape");
            return;
        }
        Replace(file, start, """
                    var asked = TargetChoice.Prepare(ctx, request, _sacrificedByActivation);
                    return TargetChoice.First(ClientBotPolicies.TargetChoiceList.Client, ctx, ctx.Self, asked, ref _aim)
                        ?? _strategy.PickTargets(ctx, _self, asked);
        """);
        foreach (var statement in body.Statements.Skip(1)) Replace(file, statement, "");
    }

    private static void Strategy(FileContext file, BlockSyntax body)
    {
        if (body.Statements.FirstOrDefault() is not { } start || !Has(start, "GraveyardExileTargetPolicy.Pick")) return;
        var original = body.Statements.TakeWhile(statement => !Has(statement, "TargetEffect.OfRequest")).ToArray();
        if (original.Length == body.Statements.Count || !Known(original,
            "GraveyardExileTargetPolicy.Pick", "TokenCopyPolicy.Pick", "ShuffleTargetPolicy.Pick", "HandRedrawPolicy.Pick",
            "request.CopyRetarget", "var delayed", "OptionalOtherPermanentTargetPolicy.Pick", "SpellCopyPolicy.Choose",
            "DividedDamagePolicy.Pick", "GoadTargetPolicy.Pick", "NamedCounterTargetPolicy.Pick",
            "AttackRewardPolicy.HostForCast", "AttackRewardPolicy.HostForEquip", "DrawRule.PickPlayers"))
        {
            file.Skipped(start, "legacy target ranking boundary was not found");
            return;
        }
        Replace(file, start, """
                object? aim = null;
                var rules = request.CopyRetarget is null ? ClientBotPolicies.TargetChoiceList.Strategy
                    : ClientBotPolicies.TargetChoiceList.BeforeRetarget;
                if (TargetChoice.First(rules, ctx, self, request, ref aim) is { } picks) return picks;
                if (request.CopyRetarget is { } copy) return PickNewTargets(ctx, self, request, copy, sink);
                var delayed = request.Effect is Majik.Core.Definitions.EffectDef.ExileThenReturn;
        """);
        foreach (var statement in original.Skip(1)) Replace(file, statement, "");
    }

    private static bool Known(IEnumerable<Microsoft.CodeAnalysis.SyntaxNode> statements, params string[] markers) =>
        statements.All(statement => markers.Any(marker => Has(statement, marker)));

    private static bool Has(Microsoft.CodeAnalysis.SyntaxNode node, string text) =>
        node.ToString().Contains(text, StringComparison.Ordinal);

    private static void Replace(FileContext file, StatementSyntax statement, string text) =>
        file.Rewritten(statement, "use the ordered target policies",
            FileContext.Replace(statement.FullSpan, text.Length == 0 ? "" : text + "\n"));
}
