using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Codemod.Rewrites;

/// <summary>Turn the two shared departure name lists into named face entries (#6085).</summary>
public sealed class DepartureCases : Rewrite
{
    public override string Name => "departure-cases";
    public override string Description => "converts the departure guard's LeavesBattlefield and DiesOrEntersGraveyard names to NamedDeparture entries";
    public override bool MayApplyTo(string text) => text.Contains("HashSet<string>", StringComparison.Ordinal)
        && (text.Contains("LeavesBattlefield", StringComparison.Ordinal) || text.Contains("DiesOrEntersGraveyard", StringComparison.Ordinal));

    public override void Visit(FileContext file)
    {
        foreach (var field in file.Root.DescendantNodes().OfType<FieldDeclarationSyntax>())
        {
            if (field.Declaration.Type.ToString() != "HashSet<string>" ||
                field.Declaration.Variables is not [{ Identifier.ValueText: var name, Initializer.Value: CollectionExpressionSyntax rows }] ||
                name is not ("LeavesBattlefield" or "DiesOrEntersGraveyard")) continue;

            var literals = rows.Elements.OfType<ExpressionElementSyntax>()
                .Select(element => element.Expression).OfType<LiteralExpressionSyntax>()
                .Where(literal => literal.Token.Value is string).ToArray();
            if (literals.Length != rows.Elements.Count)
            {
                file.Skipped(field, "a name is not a string literal");
                continue;
            }

            var firings = name == "LeavesBattlefield" ? "new(1, 1, 1)" : "DepartureFirings.Dies";
            var entries = literals.Select(literal => $"        new({literal.Token.Text}, {firings}),");
            var method = $"private static IEnumerable<NamedDeparture> {name}() =>\n    [\n{string.Join('\n', entries)}\n    ];";
            file.Rewritten(field, $"{literals.Length} names moved to departure entries", FileContext.Replace(field, method));
        }
    }
}
