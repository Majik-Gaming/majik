using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    private const string AttachmentClause = "attachment-clause ";
    private const string Otherwise = "Otherwise, ";
    private const string TurnSuffix = " during your turn.";

    private LineReading? ReadAttachmentClause(string line, CardEntity card)
    {
        if ((!line.Contains("quipped ", StringComparison.Ordinal) && !line.Contains("nchanted ", StringComparison.Ordinal))
            || (!StaticClause.MayHaveGuard(line) && !line.Contains(TurnSuffix, StringComparison.Ordinal)
                && !line.StartsWith("Enchanted permanent ", StringComparison.Ordinal)
                && !line.StartsWith("Enchanted artifact ", StringComparison.Ordinal))
            || LineText.IsA(card, "Creature")
            || !card.TypeLine.Contains("Aura", StringComparison.Ordinal) && !card.TypeLine.Contains("Equipment", StringComparison.Ordinal))
            return null;
        var source = NamedQualityWords.SourceFor(line, card);
        if (AttachmentPartsOf(line, source) is not { } parts
            || !card.TypeLine.Contains(parts.Equipment ? "Equipment" : "Aura", StringComparison.Ordinal))
            return null;
        return new LineReading(Name, AttachmentClause + line.Replace(",", "%2C", StringComparison.Ordinal))
        {
            NamedSource = source,
        };
    }

    private static Parts? ParseAttachmentClause(string parameters, CardEntity? card) =>
        AttachmentPartsOf(parameters[AttachmentClause.Length..].Replace("%2C", ",", StringComparison.Ordinal), card);

    private static Parts? AttachmentPartsOf(string line, CardEntity? card)
    {
        if (!StaticClause.TryStripLabel(line, out var clause, out var label)) return null;
        var sentences = clause.Split(". ", StringSplitOptions.None);
        List<Parts> arms = [];
        string? subject = null;
        for (var i = 0; i < sentences.Length; i++)
        {
            var sentence = i == sentences.Length - 1 ? sentences[i] : sentences[i] + ".";
            var arm = ReadAttachmentArm(sentence, subject, arms.Count == 1 && sentences.Length == 2 ? arms[0].AttachmentFilter : null, card);
            if (arm is null || subject is not null && subject != arm.Subject) return null;
            subject = arm.Subject;
            arms.Add(arm.Parts);
        }
        if (arms.Count == 1 && arms[0].AttachmentFilter is null && subject is not ("enchanted permanent" or "enchanted artifact")
            || arms.Count > 1 && arms.Skip(1).Any(p => p.AttachmentFilter is null)) return null;
        var printed = StaticClause.WithLabel(string.Join(' ', arms.Select(arm => arm.AttachmentPrinted)), label);
        return printed == line ? arms[0] with { AttachmentPrinted = printed, AttachmentFollowing = [.. arms.Skip(1)] } : null;
    }

    private sealed record AttachmentArm(string Subject, Parts Parts);

    private static AttachmentArm? ReadAttachmentArm(string sentence, string? previous, ObjectFilter? otherwise, CardEntity? card)
    {
        if (sentence.StartsWith(Otherwise, StringComparison.Ordinal))
            return otherwise is null ? null : ReadAttachmentBody(sentence[Otherwise.Length..], previous, null, card, afterOtherwise: !otherwise);

        AttachmentArm? found = null;
        foreach (var (guard, body) in AttachmentGuards(sentence))
        {
            if (ReadAttachmentBody(body, previous, guard, card) is not { } read) continue;
            if (found is not null) return null;
            found = read;
        }
        return found ?? ReadAttachmentBody(sentence, previous, null, card);
    }

    private static IEnumerable<(StaticClause.Guard Guard, string Body)> AttachmentGuards(string sentence)
    {
        if (sentence.EndsWith(TurnSuffix, StringComparison.Ordinal))
            yield return (new(StaticClause.Placement.DuringLast, "during your turn"), sentence[..^TurnSuffix.Length] + ".");
        foreach (var guard in StaticClause.SplitGuard(sentence)) yield return guard;
    }

    private static AttachmentArm? ReadAttachmentBody(string body, string? previous, StaticClause.Guard? guard,
        CardEntity? card, ObjectFilter? afterOtherwise = null)
    {
        if (StaticClause.MatchGroupBonus(body) is not { Success: true } match
            || StaticClause.ReadGroupParts(match, IsAttachedKeyword) is not { } parts) return null;
        var first = afterOtherwise is not null || guard is { Placement: StaticClause.Placement.First or StaticClause.Placement.During };
        var subject = first ? match.Groups["subject"].Value : SliceInfo.Lower(match.Groups["subject"].Value);
        var antecedent = subject == "it" ? previous ?? (guard is { } when ? StaticClause.AttachmentInGuard(when.Words) : null) : subject;
        if (antecedent is not ("equipped creature" or "enchanted creature" or "enchanted permanent" or "enchanted artifact")) return null;
        var filter = afterOtherwise;
        if (guard is { } test && (filter = StaticClause.ReadAttachmentGuard(test.Words, antecedent, card)) is null) return null;
        var text = StaticClause.PrintBonus(parts.Size?.ToString(), parts.Keywords, additional: match.Groups["additional"].Success);
        var written = $"{(first ? subject : SliceInfo.Sentence(subject))} {text}";
        if (written + "." != body || afterOtherwise is not null && subject != "it") return null;
        var printed = guard is { } read ? read.Print(written, ".") : (afterOtherwise is null ? "" : Otherwise) + body;
        return new(antecedent, new Parts(antecedent == "equipped creature" ? Equipped : Enchanted, parts.Size?.Values, parts.Keywords)
        {
            AttachmentFilter = filter,
            AttachmentPrinted = printed,
        });
    }

    internal static AbilityDef.Static AttachmentBonus(Parts parts) => new(Effect(parts.Change, parts.Keywords.Select(SliceInfo.Sentence),
        StaticClause.Affects(Selector.AttachedTo, parts.AttachmentFilter, asksBearer: true)));

    private static AbilityDef DefineAttachment(Parts parts) => parts.AttachmentFollowing.IsDefaultOrEmpty
        ? AttachmentBonus(parts)
        : new StaticAttachedBonuses(Seq.Of([AttachmentBonus(parts), .. parts.AttachmentFollowing.Select(AttachmentBonus)]));

    private static AbilitySourceCall? WriteAttachmentClause(ContinuousEffectDef effect, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        return AttachmentSource(effect, writer, unconditional: false) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", ["Majik.Core.Definitions", "Majik.Core.Layers", "Majik.Core.Targeting", .. writer.Namespaces])
            : null;
    }

    private static AbilitySourceCall? WriteAttachmentBonuses(StaticAttachedBonuses frame, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        var arms = frame.Bonuses.Select(a => AttachmentSource(a.Effect, writer, unconditional: true)).ToArray();
        return arms.Any(arm => arm is null) ? null : AbilitySourceCall.Needing(
            $"WithAbility(new StaticAttachedBonuses(Seq.Of({string.Join(", ", arms)})))",
            ["Majik.Core.Definitions", "Majik.Core.Layers", "Majik.Core.Targeting", .. writer.Namespaces]);
    }

    private static string? AttachmentSource(ContinuousEffectDef effect, DefinitionSourceWriter writer, bool unconditional)
    {
        if (effect.Affects is not AttachedToSelector attached || Written(effect, attached) is not { } written) return null;
        var selector = attached.Filter switch
        {
            ObjectFilter.AnyObject when unconditional => "Selector.AttachedTo",
            ObjectFilter.And(ObjectFilter.AnyObject, var guard) when StaticClause.LegalAttachmentGuard(guard)
                && writer.Filter(attached.Filter) is { } filter => $"Selector.AttachedToMatching({filter})",
            _ => null,
        };
        if (selector is null) return null;
        List<string> parts = [];
        if (written.Change is { } size)
            parts.Add($"new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(size.Power)}, {DefinitionLiterals.Number(size.Toughness)}))");
        if (!written.Keywords.IsEmpty)
            parts.Add($"new LayerPart.Abilities(AbilityChange.{AbilityAdditionSource(written.Keywords)})");
        return $"new AbilityDef.Static(ContinuousEffectDef.Of({selector},\n            "
            + string.Join(",\n            ", parts) + "))";
    }
}
