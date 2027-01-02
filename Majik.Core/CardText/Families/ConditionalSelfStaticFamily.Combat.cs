using Majik.Core.Layers;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class ConditionalSelfStaticFamily
{
    private const string Additional = "an additional ";
    private const string OverrideDefender = "can attack as though it didn't have defender";
    internal static RuleChange[]? CombatRules(string clause)
    {
        var words = clause.StartsWith(", and ", StringComparison.Ordinal) ? clause[6..]
            : clause.StartsWith(" and ", StringComparison.Ordinal) ? clause[5..] : clause;
        var changes = words.Split(" and it ").Select(word => StaticClause.ReadCombatRule(word)).ToArray();
        return changes.All(change => change.Count > 0) ? changes.SelectMany(change => change).ToArray() : null;
    }

    private static Parts? ReadGrants(StaticClause.Guard guard, string printed)
    {
        if (CharacteristicGrants(guard, printed) is { } plain) return plain;
        if (!printed.EndsWith('.') || printed.Contains('"')) return null;
        var body = printed[..^1];
        if (body.StartsWith(OverrideDefender, StringComparison.Ordinal) && CombatRules(body) is not null)
            return new(guard, null, [], null, Combat: body);

        var and = body.LastIndexOf(" and ", StringComparison.Ordinal);
        if (and < 0) return null;
        if (and > 0 && body[and - 1] == ',') and--;
        var tail = body[and..];
        if (CombatRules(tail) is null) return null;
        var beginning = body[..and].Replace(", has ", " and has ", StringComparison.Ordinal);
        var additional = beginning.StartsWith(Gets + Additional, StringComparison.Ordinal);
        if (additional) beginning = Gets + beginning[(Gets.Length + Additional.Length)..];
        return CharacteristicGrants(guard, beginning + ".") is { } characteristics
            ? characteristics with { Combat = tail, Additional = additional } : null;
    }

    private static Parts? CharacteristicGrants(StaticClause.Guard guard, string printed)
    {
        if (Grants(printed) is var (change, words, quote, quotedForm)) return new(guard, change, words, quote, quotedForm);
        if (!printed.EndsWith('.') || Form().Match(printed) is not { Success: true } match
            || ReadBaseForm(match) is not { } form) return null;
        var tail = printed[match.Length..^1];
        if (tail.Length == 0) return new(guard, null, [], null, form);
        const string repeats = " and has ";
        var separator = tail.StartsWith(repeats, StringComparison.Ordinal) ? repeats
            : tail.StartsWith(", ", StringComparison.Ordinal) ? ", "
            : tail.StartsWith(" and ", StringComparison.Ordinal) ? " and " : null;
        if (separator is null) return null;
        var list = tail[separator.Length..];
        if (separator == ", " && list.IndexOf(',') is >= 0 and var comma && comma == list.LastIndexOf(','))
            list = list.Remove(comma, 1);
        return StaticBonusFamily.KeywordsOf(list, StaticBonusFamily.IsAttachedKeyword) is { } keywords
            ? new(guard, null, keywords, null, form, RepeatsHas: separator == repeats) : null;
    }

    private static bool WritesCombat(RuleEffects.StaticCombatRule rule) =>
        rule.Affects is SourceSelector { Filter: not ObjectFilter.AnyObject }
        && (rule.Characteristics.Count > 0 || rule.Changes.Any(change => change is RuleChange.AttacksAsThoughNoDefender));
}
