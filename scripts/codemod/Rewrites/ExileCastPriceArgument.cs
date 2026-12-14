using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>
/// #5835 — CR 118.6: a permission to play a card from exile says what it
/// charges, the card's mana cost or nothing, never a number read off the card:
/// a card with no mana cost reads as zero, and is not free.
///
/// <para><b>Finds</b> the price argument of <c>Card.GrantRuntimeExileCast</c>,
/// <c>ExilePlayPermission.Grant</c> and <c>ExilePlayPermission.GrantUntil</c>.</para>
///
/// <para><b>Rewrites</b> <c>card.ManaCostValue</c>, read from the card being
/// granted, to <c>PermittedCastPrice.ItsManaCost</c>, and <c>ManaCost.Zero</c> to
/// <c>PermittedCastPrice.WithoutPayingItsManaCost</c>, adding
/// <c>using Majik.Core.Costs;</c> where the file has other usings and not that
/// one.</para>
///
/// <para><b>Leaves</b>, with the reason: any other price (a written cost, a
/// variable), another card's mana value, the madness window, and a call whose
/// receiver it cannot type.</para>
/// </summary>
public sealed class ExileCastPriceArgument : Rewrite
{
    private const string Costs = "Majik.Core.Costs";

    public override string Name => "exile-cast-price";

    public override string Description =>
        "the price of an exile permission, `card.ManaCostValue` or `ManaCost.Zero`, becomes an `PermittedCastPrice` (#5835; CR 118.6)";

    public override bool MayApplyTo(string text) =>
        text.Contains("GrantRuntimeExileCast(", StringComparison.Ordinal)
        || text.Contains("ExilePlayPermission.Grant", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        foreach (var call in file.Root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (GrantCalled(file.Model, call) is not { } grant)
            {
                if (NamesAGrantThatDoesNotBind(file.Model, call))
                {
                    file.Skipped(call, "the call could not be bound here (the compilation has no implicit usings): a person checks it");
                }

                continue;
            }

            var args = call.ArgumentList.Arguments;
            var onTheCard = grant == "GrantRuntimeExileCast";
            var priceIndex = onTheCard ? 1 : 2;
            var price = Roslyn.NamedArgument(call.ArgumentList, "cost")
                ?? (args.Count > priceIndex && args[priceIndex].NameColon is null ? args[priceIndex] : null);
            if (price is null || IsAlreadyAPrice(file.Model, price.Expression)) continue;

            if (Roslyn.NamedArgument(call.ArgumentList, "isMadness") is not null || (onTheCard && args.Count > 3))
            {
                file.Skipped(call, "the madness window is its own grant (GrantMadnessCast, CR 702.35b)");
                continue;
            }

            var granted = onTheCard
                ? (call.Expression as MemberAccessExpressionSyntax)?.Expression
                : args.FirstOrDefault()?.Expression;
            string member;
            if (IsZero(file.Model, price.Expression))
            {
                member = "WithoutPayingItsManaCost";
            }
            else if (price.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ManaCostValue" } read)
            {
                if (granted is null || !SyntaxFactory.AreEquivalent(granted, read.Expression))
                {
                    file.Skipped(call, "priced from another object's mana value");
                    continue;
                }

                member = "ItsManaCost";
            }
            else
            {
                file.Skipped(call, "a price that is neither the card's mana value nor zero: a person decides which it means");
                continue;
            }

            var (type, addUsing) = PriceType(file);
            var argument = price.NameColon is null ? $"{type}.{member}" : $"price: {type}.{member}";
            var edit = FileContext.Replace(price, argument);
            if (addUsing is { } import)
            {
                file.Rewritten(call, $"priced as {member}", edit, import);
            }
            else
            {
                file.Rewritten(call, $"priced as {member}", edit);
            }
        }
    }

    /// <summary>The grant the call makes, or null. A call whose arguments no
    /// longer fit the method (the sweep's own starting state) still names it.</summary>
    private static string? GrantCalled(SemanticModel model, InvocationExpressionSyntax call)
    {
        var info = model.GetSymbolInfo(call);
        var method = info.Symbol as IMethodSymbol ?? info.CandidateSymbols.OfType<IMethodSymbol>().FirstOrDefault();
        return method switch
        {
            { Name: "GrantRuntimeExileCast" } when Roslyn.IsType(method.ContainingType, "Majik.Core.Cards", "Card") => method.Name,
            { Name: "Grant" or "GrantUntil" }
                when Roslyn.IsType(method.ContainingType, "Majik.Core.Keywords", "ExilePlayPermission") => method.Name,
            _ => null,
        };
    }

    // By name only, where the receiver's type is unknown: never silently passed over.
    private static bool NamesAGrantThatDoesNotBind(SemanticModel model, InvocationExpressionSyntax call)
    {
        var info = model.GetSymbolInfo(call);
        return info.Symbol is null && info.CandidateSymbols.IsEmpty
            && call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GrantRuntimeExileCast" };
    }

    // The member named, or a value of the type (a grant passing on the price it was given).
    private static bool IsAlreadyAPrice(SemanticModel model, ExpressionSyntax expression) =>
        (expression is MemberAccessExpressionSyntax { Expression: var owner }
            && owner.ToString().EndsWith("PermittedCastPrice", StringComparison.Ordinal))
        || Roslyn.IsType(model.GetTypeInfo(expression).Type, Costs, "PermittedCastPrice");

    private static bool IsZero(SemanticModel model, ExpressionSyntax expression) =>
        model.GetSymbolInfo(expression).Symbol is { Name: "Zero", IsStatic: true } zero
        && Roslyn.IsType(zero.ContainingType, "Majik.Core.ValueObjects", "ManaCost");

    /// <summary>How to name the enum here, and the using directive to add for it.</summary>
    private static (string Type, Edit? Using) PriceType(FileContext file)
    {
        var usings = file.Root.DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Where(u => u.Alias is null && u.StaticKeyword == default && u.Name is not null)
            .ToList();
        if (usings.Any(u => u.Name!.ToString() == Costs)) return ("PermittedCastPrice", null);
        if (usings.Count == 0) return ($"{Costs}.PermittedCastPrice", null);

        var before = usings.LastOrDefault(u => string.CompareOrdinal(u.Name!.ToString(), Costs) < 0);
        var edit = before is null
            ? new Edit(new TextSpan(usings[0].SpanStart, 0), $"using {Costs};{file.Eol}")
            : new Edit(new TextSpan(before.Span.End, 0), $"{file.Eol}using {Costs};");
        return ("PermittedCastPrice", edit);
    }
}
