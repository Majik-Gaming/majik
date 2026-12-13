using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>Replaces a factory's fixed battlefield rider with the reducer read from its printed paragraph.</summary>
public sealed partial class FilteredSpellReductions : Rewrite
{
    public override string Name => "filtered-spell-reductions";
    public override string Description => "Replace fixed controller spell reduction delegates with their printed frame";
    public override bool MayApplyTo(string text) => text.Contains("new SpellCostReductionAbility(", StringComparison.Ordinal);

    [GeneratedRegex(@"\A(?:[A-Z][A-Za-z ]* spells you cast cost|Each spell you cast that's [a-z ]+ costs) \{(?<amount>[1-9][0-9]*)\} less to cast\.\z")]
    private static partial Regex Printed();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex SlugSeparator();

    public override void Visit(FileContext file)
    {
        foreach (var site in file.Root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
        {
            if (site.Type.ToString() != "SpellCostReductionAbility") continue;
            if (file.Model.GetSymbolInfo(site).Symbol is not IMethodSymbol ctor ||
                !Roslyn.IsType(ctor.ContainingType, "Majik.Core.Costs", "SpellCostReductionAbility"))
            {
                file.Skipped(site, "unbound legacy reducer");
                continue;
            }
            RewriteRegistration(file, site);
        }
    }

    private static void RewriteRegistration(FileContext file, ObjectCreationExpressionSyntax site)
    {
        if (site.Parent?.Parent?.Parent is not InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "AddAbility", Expression: IdentifierNameSyntax receiver },
                Parent: ExpressionStatementSyntax statement,
            }
            || statement.FirstAncestorOrSelf<ClassDeclarationSyntax>() is not { } factory
            || factory.Members.Any(m => m is FieldDeclarationSyntax f && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "PrintedReduction")))
        {
            file.Skipped(site, "expected one direct factory registration");
            return;
        }

        var name = factory.AttributeLists.SelectMany(l => l.Attributes)
            .Where(a => a.Name.ToString() == "CardName")
            .Select(a => a.ArgumentList?.Arguments.FirstOrDefault()?.Expression)
            .OfType<LiteralExpressionSyntax>().Select(l => l.Token.ValueText).FirstOrDefault();
        var args = site.ArgumentList!;
        var body = (Roslyn.NamedArgument(args, "reduction")?.Expression as LambdaExpressionSyntax)?.ExpressionBody;
        var description = Roslyn.NamedArgument(args, "description")?.Expression;
        if (name is null || body is null || file.Model.GetConstantValue(body).Value is not int amount
            || description is null || file.Model.GetConstantValue(description).Value is not string legacy)
        {
            file.Skipped(site, "expected a named card and a fixed reduction with a constant description");
            return;
        }

        var slug = SlugSeparator().Replace(name.ToLowerInvariant(), "-").Trim('-');
        var path = Path.Combine("Majik.Core", "CardData", "Records", slug + ".tsv");
        var rows = File.Exists(path) ? File.ReadLines(path).Select(l => l.Split('\t', 4))
            .Where(r => r.Length == 4 && r[0] == name && Printed().IsMatch(r[3])).ToArray() : [];
        if (rows.Length != 1 || !int.TryParse(rows[0][1], out var paragraph)
            || Printed().Match(rows[0][3]).Groups["amount"].Value != amount.ToString(CultureInfo.InvariantCulture)
            || !MatchesRegistration(legacy, rows[0][3]))
        {
            file.Skipped(site, "expected one matching printed paragraph in the card record");
            return;
        }

        var text = SymbolDisplay.FormatLiteral(rows[0][3], quote: true);
        var field = $"{file.Eol}    private static readonly Majik.Core.Definitions.CostModifierDef PrintedReduction =" +
            $"{file.Eol}        Majik.Core.CardText.Families.CostModifierFamily.ReadPrinted({paragraph}, {text});{file.Eol}";
        file.Rewritten(site, "build the printed generic reduction once",
            FileContext.Replace(new TextSpan(factory.OpenBraceToken.Span.End, 0), field),
            FileContext.Replace(statement, $"Majik.Core.CardText.Families.CostModifierFamily.Materialize({receiver}, PrintedReduction);"));
    }

    private static bool MatchesRegistration(string legacy, string printed) => legacy == printed ||
        // #3988: this legacy description incorrectly limited the red/green clause to instants and sorceries.
        (legacy == "Red instant and sorcery spells you cast cost {1} less to cast. Green instant and sorcery spells you cast cost {1} less to cast."
            && printed == "Each spell you cast that's red or green costs {1} less to cast.");
}
