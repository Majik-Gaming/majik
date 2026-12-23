using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

public sealed partial class CostModifierFamily
{
    [GeneratedRegex(@"\AAffinity for (?<noun>[A-Za-z ]+?)(?: \(This spell costs \{1\} less to cast for each [A-Za-z ]+ you control\.\))?\z")]
    private static partial Regex Affinity();

    [GeneratedRegex(@"\AThis spell costs \{(?<factor>[1-9][0-9]*)\} less to cast for each (?<noun>[A-Za-z ]+?) (?:(?<all>on the battlefield)|you control(?: with power (?<power>[1-9][0-9]*) or greater)?)\.\z")]
    private static partial Regex PerPermanent();

    [GeneratedRegex(@"\AThis spell costs \{X\} less to cast, where X is the total (?<measure>power|mana value) of (?<noun>[A-Za-z ]+) you control\.\z")]
    private static partial Regex Aggregate();

    internal static CostModifierDef? ReadSpellReduction(string line)
    {
        if (ReadDrawReduction(line) is { } draw) return draw;

        if (line is "Undaunted" or "Undaunted (This spell costs {1} less to cast for each opponent.)")
            return SpellReduction(1, new CostZoneAmount(CostZoneScope.Opponents, CostZoneMeasure.Count), CostKeyword.Undaunted);

        var affinity = Affinity().Match(line);
        if (affinity.Success && PermanentFilter(affinity, plural: true) is { } affinityFilter)
            return SpellReduction(1, new CostZoneAmount(CostZoneScope.Own, CostZoneMeasure.Count, affinityFilter), CostKeyword.Affinity);

        var count = PerPermanent().Match(line);
        if (count.Success && PermanentFilter(count, plural: false) is { } countFilter
            && int.TryParse(count.Groups["factor"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var factor))
        {
            var power = count.Groups["power"];
            var minimum = 0;
            if (power.Success && !int.TryParse(power.Value, NumberStyles.None, CultureInfo.InvariantCulture, out minimum))
                return null;
            return SpellReduction(factor, new CostZoneAmount(count.Groups["all"].Success ? CostZoneScope.All : CostZoneScope.Own,
                CostZoneMeasure.Count, countFilter, power.Success ? minimum : null));
        }

        var aggregate = Aggregate().Match(line);
        if (!aggregate.Success || PermanentFilter(aggregate, plural: true) is not { } sumFilter) return null;
        var measure = aggregate.Groups["measure"].Value == "power" ? CostZoneMeasure.Power : CostZoneMeasure.ManaValue;
        return SpellReduction(1, new CostZoneAmount(CostZoneScope.Own, measure, sumFilter));
    }

    private static CostModifierDef SpellReduction(int factor, CostAmount amount, CostKeyword keyword = CostKeyword.None) =>
        new(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, factor,
            Amount: amount) { PrintedKeyword = keyword };

    private static CostSpellFilter? PermanentFilter(Match match, bool plural)
    {
        var noun = match.Groups["noun"].Value;
        if (!plural) return ParseIntersection(noun, colorsOnly: false);
        var split = noun.LastIndexOf(' ') + 1;
        var singular = noun[split..] switch
        {
            "Allies" => "Ally",
            "Elves" => "Elf",
            "Plains" or "Equipment" => noun[split..],
            var last when last.EndsWith('s') => last[..^1],
            var last => last,
        };
        return ParseIntersection(noun[..split] + singular, colorsOnly: false);
    }

    internal static string RenderSpellReduction(CostModifierDef node, CostZoneAmount amount)
    {
        if (node.PrintedKeyword == CostKeyword.Undaunted) return "Undaunted";
        var noun = Print(amount.Filter!);
        if (node.PrintedKeyword == CostKeyword.Affinity) return $"Affinity for {Plural(noun)}";
        if (amount.Measure != CostZoneMeasure.Count)
        {
            var measure = amount.Measure == CostZoneMeasure.Power ? "power" : "mana value";
            return $"This spell costs {{X}} less to cast, where X is the total {measure} of {Plural(noun)} you control.";
        }
        var subject = amount.Scope == CostZoneScope.All ? "on the battlefield" : "you control";
        var threshold = amount.MinimumPower is { } power ? $" with power {power.ToString(CultureInfo.InvariantCulture)} or greater" : "";
        return $"This spell costs {{{node.Generic.ToString(CultureInfo.InvariantCulture)}}} less to cast for each {noun} {subject}{threshold}.";
    }

    private static string Plural(string noun) => noun switch
    {
        "Ally" => "Allies",
        "Elf" => "Elves",
        "Plains" or "Equipment" => noun,
        _ => noun + "s",
    };
}
