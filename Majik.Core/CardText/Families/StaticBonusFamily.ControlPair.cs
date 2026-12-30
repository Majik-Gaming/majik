using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    private const string ControlPairPrefix = "control-pair ";
    private const string Self = "this creature";

    private LineReading? ReadControlPair(string line, CardEntity card)
    {
        if (!line.Contains("this creature gets ", StringComparison.Ordinal)
            || !line.Contains(" creatures you control ", StringComparison.Ordinal)
            || !LineText.IsA(card, "Creature") || !HasItsChoice(card, line)
            || ReadControlPairParts(line) is not { } pair || pair.Printed != line)
            return null;
        return new(Name, ControlPairPrefix + line.Replace(",", "%2C", StringComparison.Ordinal));
    }

    private static string DecodeControlPair(string parameters) =>
        parameters[ControlPairPrefix.Length..].Replace("%2C", ",", StringComparison.Ordinal);

    internal static bool IsControlPair(string parameters) => parameters.StartsWith(ControlPairPrefix, StringComparison.Ordinal);

    private sealed record ControlPair(StaticBonusPair Frame, Parts Group, string Printed);

    private static ControlPair? ReadControlPairParts(string line)
    {
        if (!StaticClause.TryStripLabel(line, out var body, out var label)) return null;
        foreach (var (guard, grants) in StaticClause.SplitGuard(body))
        {
            if (guard.Placement != StaticClause.Placement.First
                || StaticClause.ReadCondition(guard.Words, null) is not ConditionDef.YouControlYourCommander condition)
                continue;
            const string and = " and ";
            for (var split = grants.IndexOf(and, StringComparison.Ordinal); split >= 0;
                 split = grants.IndexOf(and, split + and.Length, StringComparison.Ordinal))
            {
                if (StaticClause.ReadGroupBonus(SliceInfo.Sentence(grants[(split + and.Length)..])) is not
                    { Condition: null } group) continue;
                var match = StaticClause.MatchGroupBonus(grants[..split] + ".");
                if (match.Groups["subject"].Value != Self || StaticClause.ReadGroupParts(match) is not { Size: { } size } source
                    || !source.Keywords.IsEmpty) continue;
                var whole = $"{Self} {StaticClause.PrintBonus(size.ToString(), source.Keywords)}{and}{SliceInfo.Lower(group.Printed[..^1])}";
                var printed = StaticClause.WithLabel(guard.Print(whole, "."), label);
                if (printed != line) continue;
                var when = condition.AsFilter();
                var sourceBonus = new AbilityDef.Static(ContinuousEffectDef.Of(Selector.SourceMatching(when), size.LayerPart()));
                var groupBonus = new AbilityDef.Static(GroupEffect(group.Members, group.Size?.Values,
                    group.Keywords.Select(SliceInfo.Sentence), when));
                var parts = new Parts(Of, group.Size?.Values, group.Keywords, Group: group.Members)
                    { GroupCondition = when };
                return new(new(sourceBonus, groupBonus), parts, printed);
            }
        }
        return null;
    }

    private static AbilitySourceCall? WriteControlPair(StaticBonusPair pair, string cardName)
    {
        var condition = ObjectFilter.YouControlYourCommander;
        if (pair.SourceBonus.Effect.Affects is not SourceSelector { Filter: var own } || own != condition
            || pair.SourceBonus.Effect.Parts is not [LayerPart.PtModify]
            || pair.GroupBonus is not { CharacteristicDefining: false, FunctionsIn: null, Effect.Affects: ZoneSelector
                { Filter: ObjectFilter.And(ObjectFilter.SourceMatches(var groupGuard), _) } }
            || groupGuard != condition) return null;
        if (ConditionalSelfStaticFamily.Write(pair.SourceBonus, cardName) is not { } source
            || WriteGroup(pair.GroupBonus.Effect, cardName) is not { } group) return null;
        const string call = "WithAbility(";
        return new($"WithAbility(new StaticBonusPair({source.Call[call.Length..^1]}, {group.Call[call.Length..^1]}))",
            ["Majik.Core.Definitions", .. source.Namespaces, .. group.Namespaces]);
    }
}
