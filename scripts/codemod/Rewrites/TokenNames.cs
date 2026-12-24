using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>
/// CR 111.4: a token whose maker states no name is named its subtypes plus
/// "Token", and <c>TokenFactory.TokenSpec</c> derives that name itself.
///
/// <para><b>Finds</b> every construction of a <c>TokenSpec</c> that passes <c>Name</c>.</para>
///
/// <para><b>Removes</b> the argument when it only spells the subtypes (with or
/// without "Token"); a constant of the file that held it takes the derived name,
/// for the code that looks the token up. Any other name is one the card prints,
/// and becomes <c>Named:</c> (listed in the report).</para>
///
/// <para><b>Leaves</b>, with the reason: a name or subtypes not written as constants.</para>
/// </summary>
public sealed class TokenNames : Rewrite
{
    public override string Name => "token-names";

    public override string Description => "a `TokenSpec` no longer states a name that is only its subtypes (CR 111.4)";

    public override bool MayApplyTo(string text) => text.Contains("TokenSpec", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        var retitled = new HashSet<TextSpan>();
        foreach (var made in file.Root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
        {
            if (made.ArgumentList is not { } list) continue;
            var info = file.Model.GetSymbolInfo(made);
            var ctor = info.Symbol as IMethodSymbol ?? info.CandidateSymbols.OfType<IMethodSymbol>().FirstOrDefault();
            if (ctor is not { ContainingType.Name: "TokenSpec" }) continue;

            var name = Argument(list, "Name", 0);
            if (name is null) continue;
            // By position only a string is the old name; the derived record starts with the power.
            if (name.NameColon is null && file.Model.GetTypeInfo(name.Expression).Type is not { SpecialType: SpecialType.System_String }) continue;
            if (file.Model.GetConstantValue(name.Expression).Value is not string written)
            {
                file.Skipped(made, "the name is not a constant: a person derives or states it");
                continue;
            }

            if (Subtypes(file.Model, Argument(list, "Subtypes", 3)?.Expression) is not { } subtypes)
            {
                file.Skipped(made, $"the subtypes of \"{written}\" are not written here: a person compares them");
                continue;
            }

            var derived = subtypes + " Token";
            if (written != subtypes && written != derived)
            {
                var named = "Named: " + name.Expression;
                file.Rewritten(made, $"printed name \"{written}\"", Without(list, name),
                    new Edit(new TextSpan(list.CloseParenToken.SpanStart, 0), ", " + named));
                continue;
            }

            var edits = new List<Edit> { Without(list, name) };
            if (file.Model.GetSymbolInfo(name.Expression).Symbol is IFieldSymbol { IsConst: true } constant
                && written != derived
                && constant.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: var value }
                && value.SyntaxTree == file.Tree && retitled.Add(value.Span))
            {
                edits.Add(FileContext.Replace(value, $"\"{derived}\""));
            }

            file.Rewritten(made, $"\"{written}\" is derived", [.. edits]);
        }
    }

    // Read by the old parameter order, so that a call written for it is found after the record changed.
    private static ArgumentSyntax? Argument(ArgumentListSyntax list, string parameter, int position)
    {
        if (list.Arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == parameter) is { } named) return named;
        return position < list.Arguments.Count && list.Arguments[position].NameColon is null ? list.Arguments[position] : null;
    }

    // The argument, its comma and what stands up to the next argument.
    private static Edit Without(ArgumentListSyntax list, ArgumentSyntax argument)
    {
        var i = list.Arguments.IndexOf(argument);
        var end = i + 1 < list.Arguments.Count ? list.Arguments[i + 1].SpanStart : argument.Span.End;
        return new Edit(TextSpan.FromBounds(argument.SpanStart, end), "");
    }

    // "Human Soldier" for `new[] { CardSubtype.Human, CardSubtype.Soldier }` or `[...]`.
    private static string? Subtypes(SemanticModel model, ExpressionSyntax? written)
    {
        IEnumerable<ExpressionSyntax>? items = written switch
        {
            ImplicitArrayCreationExpressionSyntax a => a.Initializer.Expressions,
            ArrayCreationExpressionSyntax { Initializer: { } init } => init.Expressions,
            CollectionExpressionSyntax c => c.Elements.Select(e => (e as ExpressionElementSyntax)?.Expression!),
            _ => null,
        };
        if (items is null) return null;
        var names = new List<string>();
        foreach (var item in items)
        {
            if (item is not MemberAccessExpressionSyntax member) return null;
            names.Add(Printed(member.Name.Identifier.ValueText));
        }
        return names.Count == 0 ? null : string.Join(' ', names);
    }

    // The members of CardSubtype whose printed word differs (Majik.Core's SubtypeNames).
    private static string Printed(string member) => member switch
    {
        "AssemblyWorker" => "Assembly-Worker",
        "TimeLord" => "Time Lord",
        _ => member,
    };
}
