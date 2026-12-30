using Majik.Core.CardData;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    private const string AttachmentClause = "attachment-clause ";

    private LineReading? ReadAttachmentClause(string line, CardEntity card)
    {
        if (!line.Contains("quipped creature ", StringComparison.Ordinal) && !line.Contains("nchanted creature ", StringComparison.Ordinal)
            || !StaticClause.MayHaveGuard(line) || LineText.IsA(card, "Creature")
            || !card.TypeLine.Contains("Aura", StringComparison.Ordinal) && !card.TypeLine.Contains("Equipment", StringComparison.Ordinal))
            return null;
        if (AttachmentPartsOf(line) is not { } parts
            || !card.TypeLine.Contains(parts.Equipment ? "Equipment" : "Aura", StringComparison.Ordinal))
            return null;
        return new LineReading(Name, AttachmentClause + line.Replace(",", "%2C", StringComparison.Ordinal));
    }

    private static Parts? ParseAttachmentClause(string parameters) =>
        AttachmentPartsOf(parameters[AttachmentClause.Length..].Replace("%2C", ",", StringComparison.Ordinal));

    private static Parts? AttachmentPartsOf(string line)
    {
        if (!StaticClause.TryStripLabel(line, out var clause, out var label)) return null;
        Parts? found = null;
        foreach (var (guard, body) in StaticClause.SplitGuard(clause))
        {
            var conditionFirst = guard.Placement == StaticClause.Placement.First;
            if (StaticClause.MatchGroupBonus(body) is not { Success: true } match
                || StaticClause.ReadGroupParts(match) is not { } parts
                || StaticClause.ReadPlayerCondition(guard.Words)?.AsFilter() is not { } filter) continue;
            var subject = match.Groups["subject"].Value;
            var equipment = subject == (conditionFirst ? "equipped creature" : "Equipped creature");
            if (!equipment && subject != (conditionFirst ? "enchanted creature" : "Enchanted creature")) continue;
            var text = StaticClause.PrintBonus(parts.Size?.ToString(), parts.Keywords, additional: match.Groups["additional"].Success);
            var written = $"{subject} {text}";
            var printed = StaticClause.WithLabel(guard.Print(written, "."), label);
            if (written + "." != body || printed != line) continue;
            if (found is not null) return null;
            found = new Parts(equipment ? Equipped : Enchanted, parts.Size?.Values, parts.Keywords)
            {
                AttachmentCondition = filter,
                AttachmentPrinted = printed,
            };
        }
        return found;
    }

    private static AbilitySourceCall? WriteAttachmentClause(ContinuousEffectDef effect, string cardName)
    {
        if (effect.Affects is not AttachedToSelector
            { Filter: ObjectFilter.And(ObjectFilter.AnyObject, ObjectFilter.SourceMatches(var guard)) }
            || !guard.ReadsOnlyPlayerFacts || Written(effect, guard) is not { } written
            || written.Keywords.Any(NeedsItsOwnRecord)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (writer.Filter(((AttachedToSelector)effect.Affects).Filter) is not { } filter) return null;
        List<string> parts = [];
        if (written.Change is { } size)
            parts.Add($"new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(size.Power)}, {DefinitionLiterals.Number(size.Toughness)}))");
        if (!written.Keywords.IsEmpty)
            parts.Add($"new LayerPart.Abilities(AbilityChange.AddKeywords({string.Join(", ", written.Keywords.Select(DefinitionLiterals.Literal))}))");
        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedToMatching({filter}),\n            "
            + string.Join(",\n            ", parts) + ")))",
            ["Majik.Core.Layers", "Majik.Core.Targeting", .. writer.Namespaces]);
    }
}
