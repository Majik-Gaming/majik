using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>Reads each factory's affinity registration from its printed paragraph.</summary>
public sealed class PrintedAffinity : Rewrite
{
    public override string Name => "printed-affinity";
    public override string Description => "Replace AffinityFor registrations with printed cost modifier frames";
    public override bool MayApplyTo(string text) => text.Contains("CostReductionAbility.AffinityFor(", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        foreach (var call in file.Root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax
                { Expression: IdentifierNameSyntax { Identifier.ValueText: "CostReductionAbility" }, Name.Identifier.ValueText: "AffinityFor" }) continue;
            if (file.Model.GetSymbolInfo(call).Symbol is not IMethodSymbol method
                || !Roslyn.IsType(method.ContainingType, "Majik.Core.Costs", "CostReductionAbility")
                || call.Parent?.Parent?.Parent is not InvocationExpressionSyntax
                {
                    Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "AddAbility", Expression: IdentifierNameSyntax card },
                    Parent: ExpressionStatementSyntax statement,
                }
                || statement.FirstAncestorOrSelf<ClassDeclarationSyntax>() is not { } factory)
            {
                file.Skipped(call, "expected a direct factory affinity registration");
                continue;
            }

            var name = factory.AttributeLists.SelectMany(l => l.Attributes).Where(a => a.Name.ToString() == "CardName")
                .Select(a => a.ArgumentList?.Arguments.FirstOrDefault()?.Expression)
                .OfType<LiteralExpressionSyntax>().Select(l => l.Token.ValueText).FirstOrDefault();
            var subject = (call.ArgumentList.Arguments.SingleOrDefault()?.Expression as MemberAccessExpressionSyntax)?.Name.Identifier.ValueText;
            if (name is null || subject is not ("Artifact" or "Creature"))
            {
                file.Skipped(call, "expected a named card with affinity for artifacts or creatures");
                continue;
            }

            var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            var path = Path.Combine("Majik.Core", "CardData", "Records", slug + ".tsv");
            var printed = $"Affinity for {subject.ToLowerInvariant()}s";
            var rows = File.Exists(path) ? File.ReadLines(path).Select(l => l.Split('\t', 4))
                .Where(r => r.Length == 4 && r[0] == name && r[3] == printed).ToArray() : [];
            if (rows.Length != 1 || !int.TryParse(rows[0][1], out var paragraph))
            {
                file.Skipped(call, "expected one matching affinity paragraph in the card record");
                continue;
            }

            var literal = SymbolDisplay.FormatLiteral(printed, quote: true);
            var field = $"{file.Eol}    private static readonly Majik.Core.Definitions.CostModifierDef PrintedReduction =" +
                $"{file.Eol}        Majik.Core.CardText.Families.CostModifierFamily.ReadPrinted({paragraph}, {literal});{file.Eol}";
            file.Rewritten(call, "build the printed affinity once",
                FileContext.Replace(new TextSpan(factory.OpenBraceToken.Span.End, 0), field),
                FileContext.Replace(statement, $"Majik.Core.CardText.Families.CostModifierFamily.Materialize({card}, PrintedReduction);"));
        }
    }
}
