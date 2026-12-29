using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    private const string AttachmentClause = "attachment-clause ";

    private LineReading? ReadAttachmentClause(string line, CardEntity card)
    {
        if (!StaticClause.MayHaveGuard(line) || LineText.IsA(card, "Creature")
            || !card.TypeLine.Contains("Aura", StringComparison.Ordinal) && !card.TypeLine.Contains("Equipment", StringComparison.Ordinal))
            return null;
        var parameters = AttachmentClause + line.Replace(",", "%2C", StringComparison.Ordinal);
        if (ParseAttachmentClause(parameters) is not { } parts
            || !card.TypeLine.Contains(parts.Equipment ? "Equipment" : "Aura", StringComparison.Ordinal))
            return null;
        return new LineReading(Name, parameters);
    }

    private static Parts? ParseAttachmentClause(string parameters)
    {
        var line = parameters[AttachmentClause.Length..].Replace("%2C", ",", StringComparison.Ordinal);
        if (!StaticClause.TryStripLabel(line, out var clause, out var label)) return null;
        Parts? found = null;
        foreach (var (guard, body) in StaticClause.SplitGuard(clause))
        {
            var conditionFirst = guard.Placement == StaticClause.Placement.First;
            if (Shape.Match(conditionFirst ? SliceInfo.Sentence(body) : body) is not { Success: true } match
                || StaticClause.ReadPlayerCondition(guard.Words)?.AsFilter() is not { } filter) continue;
            var change = StaticClause.ReadChange(match);
            if (change is null && match.Groups["power"].Success) continue;
            var names = match.Groups["gets"].Success ? match.Groups["gets"].Value : match.Groups["has"].Value;
            var keywords = names.Length == 0 ? ImmutableArray<string>.Empty : KeywordsOf(names);
            if (keywords is null) continue;
            var subject = match.Groups["subject"].Value;
            var amount = change?.ToString();
            if (match.Groups["additional"].Success) amount = "an additional " + amount;
            var printedSubject = conditionFirst ? SliceInfo.Lower(subject) : subject;
            var written = $"{printedSubject} creature {StaticClause.PrintBonus(amount, keywords.Value)}";
            var printed = StaticClause.WithLabel(guard.Print(written, "."), label);
            if (printed != line) continue;
            if (found is not null) return null;
            found = new Parts(SliceInfo.Lower(subject), change?.Values, keywords.Value)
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
            || !guard.ReadsOnlyPlayerFacts || Written(effect, guard) is not { } written) return null;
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
