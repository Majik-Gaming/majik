using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>Make the resolution wait for each draw and its replacement choices (CR 121.6).</summary>
public sealed class AwaitedDraws : Rewrite
{
    public override string Name => "awaited-draws";
    public override string Description => "Await each Fx.DrawCards call with the resolution that performs it.";
    public override bool MayApplyTo(string text) => text.Contains("DrawCards", StringComparison.Ordinal);
    public override bool SkipsFailCheck => true;

    public override void Visit(FileContext file)
    {
        var awaiter = new ResolutionAwaiter(file, draws: true);
        foreach (var call in file.Root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not (MemberAccessExpressionSyntax { Name.Identifier.ValueText: "DrawCards" }
                or IdentifierNameSyntax { Identifier.ValueText: "DrawCards" })) continue;
            var symbols = file.Model.GetSymbolInfo(call);
            if (symbols.Symbol is not IMethodSymbol method)
            {
                file.Unrecognized(call, "cannot bind the draw call");
                continue;
            }
            if (method.ContainingType.ToDisplayString() != "Majik.Core.Primitives.Fx") continue;
            if (ResolutionAwaiter.Enclosing(call) is not { } function)
            {
                file.Unrecognized(call, "outside a resolution");
                continue;
            }
            if (function is MethodDeclarationSyntax declaration
                && file.Model.GetDeclaredSymbol(declaration) is IMethodSymbol owner
                && DeferredReason(owner) is { } deferred)
            {
                file.Skipped(call, deferred);
                continue;
            }

            var conversion = awaiter.Convert(function);
            if (conversion.Refused is { } reason)
            {
                file.Unrecognized(call, reason);
                continue;
            }
            var edits = ResolutionAwaiter.AwaitCall(call, "DrawCardsAsync", conversion.Context, -1);
            if (edits is null && call.ArgumentList.Arguments.Count == 2)
            {
                edits = ResolutionAwaiter.AwaitCall(call, "DrawCardsAsync", null, -1);
                edits = [.. edits!, new(new TextSpan(call.ArgumentList.Arguments[^1].Span.End, 0),
                    ", ctx: " + conversion.Context)];
            }
            if (edits is null)
            {
                file.Unrecognized(call, "argument list");
                continue;
            }
            file.Rewritten(call, "awaited with the draw's resolution", [.. conversion.Edits, .. edits]);
        }
    }

    // These callers cross member or file boundaries the local propagation cannot change.
    // The draw sweep handles them at their shared entry points.
    private static string? DeferredReason(IMethodSymbol owner) =>
        (owner.ContainingType.ToDisplayString(), owner.Name) switch
        {
            ("Majik.Core.CardData.Factories.ChromaticSphereFactory", "SacrificeAndCantrip")
                => "off-stack mana activation; move the draw to the mana activator",
            ("Majik.Core.CardData.Factories.CoilingRebirthFactory" or "Majik.Core.CardData.Factories.LongRiversPullFactory"
                or "Majik.Core.CardData.Factories.WildfireHowlFactory", "DeliverCardGift")
                => "cast-time gift; use the shared legacy gift hook's cast context",
            ("Majik.Core.CardData.Factories.VeilOfSummerFactory", "DrawOne")
                => "the resolution helper has callers in other projects",
            ("Majik.Core.CardData.OracleLoyaltyAbilityBinder", "DrawCards_")
                => "choose the async loyalty constructor where the binder reads a draw",
            ("Majik.Core.CardData.SagaBinder", "DrawCards")
                => "use the Saga chapter handler's context across both discard branches",
            ("Majik.Core.CardData.SpellTemplates.Templates.Library.LibrarySpellFactory", "DrawCards_")
                => "unused helper; delete it",
            ("Majik.Core.Game.TurnDriver", "DrawStepDrawAsync")
                => "turn action; use the driver's context or the bare-driver fallback",
            ("Majik.Core.Keywords.ConniveAction", "ApplyNAsync")
                => "pass the resolution through the public connive entry point",
            ("Majik.Core.Keywords.CyclingAbility", "Activate")
                => "obsolete immediate cycling helper; use an explicit context for its direct callers",
            _ => null,
        };
}
