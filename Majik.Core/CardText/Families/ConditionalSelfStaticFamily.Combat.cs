using Majik.Core.Layers;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class ConditionalSelfStaticFamily
{
    private const string Additional = "an additional ";
    private const string OverrideDefender = "can attack as though it didn't have defender";
    private static readonly (string Words, RuleChange Change)[] CombatClauses =
    [
        ("can't block", new RuleChange.CantBlock()),
        ("can't be blocked", new RuleChange.CantBeBlocked()),
        ("can't be blocked by more than one creature", new RuleChange.MaxBlockers(1)),
        ("attacks each combat if able", new RuleChange.MustAttack()),
        (OverrideDefender, new RuleChange.AttacksAsThoughNoDefender()),
    ];

    internal static RuleChange[]? CombatRules(string clause)
    {
        var words = clause.StartsWith(", and ", StringComparison.Ordinal) ? clause[6..]
            : clause.StartsWith(" and ", StringComparison.Ordinal) ? clause[5..] : clause;
        var changes = words.Split(" and it ").Select(word => CombatClauses.FirstOrDefault(c => c.Words == word).Change).ToArray();
        return changes.Length > 0 && changes.All(change => change is not null) ? changes : null;
    }

    private static Parts? ReadGrants(string printed, string condition, bool first)
    {
        if (Grants(printed) is var (plain, keywords, quote, form))
            return new(first, plain, keywords, condition, quote, form);
        if (!printed.EndsWith('.') || printed.Contains('"')) return null;
        var body = printed[..^1];
        if (body.StartsWith(OverrideDefender, StringComparison.Ordinal) && CombatRules(body) is not null)
            return new(first, null, [], condition, null, Combat: body);

        var and = body.LastIndexOf(" and ", StringComparison.Ordinal);
        if (and < 0) return null;
        if (and > 0 && body[and - 1] == ',') and--;
        var tail = body[and..];
        if (CombatRules(tail) is null) return null;
        var beginning = body[..and].Replace(", has ", " and has ", StringComparison.Ordinal);
        var additional = beginning.StartsWith(Gets + Additional, StringComparison.Ordinal);
        if (additional) beginning = Gets + beginning[(Gets.Length + Additional.Length)..];
        return Grants(beginning + ".") is var (change, words, _, _)
            ? new(first, change, words, condition, null, Combat: tail, Additional: additional) : null;
    }

    private static bool WritesCombat(RuleEffects.StaticCombatRule rule) =>
        rule.Affects is SourceSelector { Filter: not ObjectFilter.AnyObject }
        && (rule.Characteristics.Count > 0 || rule.Changes.Any(change => change is RuleChange.AttacksAsThoughNoDefender))
        && rule.Changes.All(change => CombatClauses.Any(clause => clause.Change == change));

    private static string CombatSource(RuleChange rule) => rule is RuleChange.MaxBlockers
        ? "new RuleChange.MaxBlockers(1)" : $"new RuleChange.{rule.GetType().Name}()";
}
