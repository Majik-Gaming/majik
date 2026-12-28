using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Codemod.Rewrites;

/// <summary>Moves the old generated-name set and bot declaration enumerations onto their inventories.</summary>
public sealed class GeneratedInventoryReaders : Rewrite
{
    public override string Name => "generated-inventory-readers";
    public override string Description => "replace the old compiled-card enumeration in inventory readers";
    public override bool MayApplyTo(string text) => text.Contains(".Assembly.GetTypes()", StringComparison.Ordinal);

    private static readonly Regex Names = new(
        @"^typeof\([\w.]+\)\s*\.Assembly.GetTypes\(\)\s*\.Select\(DefinitionGenerator.CardOfGenerated\)\s*\.OfType<string>\(\)(?:\s*\.ToHashSet\(StringComparer.Ordinal\))?$",
        RegexOptions.CultureInvariant);

    private static readonly Regex BotDefinitions = new(
        """^typeof\(CardDefinition\).Assembly.GetTypes\(\)\s*\.Where\(t => t.Namespace\?\.StartsWith\("Majik.Core.CardData.Defined", StringComparison.Ordinal\) == true\)\s*\.Select\(t => t.GetProperty\("Definition"(?:, BindingFlags.Public \| BindingFlags.Static)?\)\?\.GetValue\(null\)\)\s*\.OfType<CardDefinition>\(\)$""",
        RegexOptions.CultureInvariant);

    public override void Visit(FileContext file)
    {
        foreach (var call in file.Root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ToHashSet" or "OfType" })
                continue;
            var text = call.ToString();
            // The enclosing hash set is its own match; do not edit its inner enumerable twice.
            if (call.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ToHashSet" }) continue;
            if (Names.IsMatch(text))
                file.Rewritten(call, "generated printed names", FileContext.Replace(call, "GeneratedCardInventory.Names"));
            else if (BotDefinitions.IsMatch(text))
                file.Rewritten(call, "bot declaration cohort", FileContext.Replace(call, "BotDefinitionCards.InDefinedNamespace()"));
            else if (text.Contains(".Select(DefinitionGenerator.CardOfGenerated)", StringComparison.Ordinal))
                file.Skipped(call, "review the filter before replacing the compiled name enumeration");
        }
    }
}
