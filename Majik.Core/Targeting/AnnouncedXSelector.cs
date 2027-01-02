using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Rules;
using Majik.Core.Spells;

namespace Majik.Core.Targeting;

internal enum XMeasuredBy { ManaValue, Power, Toughness }

/// <summary>A target characteristic compared with the X of its source (CR 601.2b-c, 608.2b).
/// Before X is announced the comparison leaves every value open.</summary>
internal sealed record AnnouncedXSelector(Selector Basis, AnnouncedXComparison Comparison) : Selector
{
    internal override bool ReadsAnnouncedX => true;

    public override IReadOnlyList<object> Select(SelectorView view) =>
        Comparison.Restrict(TargetEvaluator.SelectFrom(Basis, view with { X = null }), view.X);
}

internal readonly record struct AnnouncedXComparison(XMeasuredBy Measure, bool? AtLeast, bool Strict)
{
    private static readonly Regex Phrase = new(
        @"\b(?:with|have|has) (?:a )?(?:different )?(?<measure>mana value|power|toughness) (?:(?<strict>less|greater) than )?X\b(?! (?:plus|minus)\b)(?: or (?<inclusive>less|greater|more))?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal string Wording => $" with {Measure switch
    {
        XMeasuredBy.Power => "power",
        XMeasuredBy.Toughness => "toughness",
        _ => "mana value",
    }} {((Strict, AtLeast) switch
    {
        (true, true) => "greater than X",
        (true, false) => "less than X",
        (_, true) => "X or greater",
        (_, false) => "X or less",
        _ => "X",
    })}";

    // Legacy target descriptions bind the comparison in the selector, next to the rest of the phrase reader.
    internal static AnnouncedXComparison? Read(string description)
    {
        if (!description.Contains(" X", StringComparison.OrdinalIgnoreCase)
            || Phrase.Match(description) is not { Success: true } match) return null;
        var measure = match.Groups["measure"].Value.ToUpperInvariant() switch
        {
            "POWER" => XMeasuredBy.Power,
            "TOUGHNESS" => XMeasuredBy.Toughness,
            _ => XMeasuredBy.ManaValue,
        };
        var strict = match.Groups["strict"];
        var comparison = strict.Success ? strict : match.Groups["inclusive"];
        return new AnnouncedXComparison(measure,
            comparison.Success ? !comparison.Value.Equals("less", StringComparison.OrdinalIgnoreCase) : null,
            strict.Success);
    }

    internal IReadOnlyList<object> Restrict(IReadOnlyList<object> pool, int? x)
    {
        if (x is not { } bound) return pool;
        var comparison = this;
        return [.. pool.Where(target => comparison.Includes(target, bound))];
    }

    internal static AnnouncedXComparison? SplitSuffix(ref string noun)
    {
        if (!noun.EndsWith(" X", StringComparison.Ordinal)
            && !noun.Contains(" X or ", StringComparison.Ordinal)) return null;
        if (Read(noun) is not { } comparison || !noun.EndsWith(comparison.Wording, StringComparison.Ordinal)) return null;
        noun = noun[..^comparison.Wording.Length];
        return comparison;
    }

    internal int? MeasureOf(object target) =>
        (Measure, target) switch
        {
            (XMeasuredBy.ManaValue, ISpell spell) => SpellManaValue.Of(spell),
            (XMeasuredBy.ManaValue, ICard card) => CurrentCharacteristics.ManaValue(card),
            (XMeasuredBy.Power, ICard card) => TargetCandidateService.PowerAndToughness(card)?.Power,
            (XMeasuredBy.Toughness, ICard card) => TargetCandidateService.PowerAndToughness(card)?.Toughness,
            _ => null,
        };
    internal bool Includes(object target, int x) =>
        MeasureOf(target) is { } measured && (AtLeast switch
        {
            true => Strict ? measured > x : measured >= x,
            false => Strict ? measured < x : measured <= x,
            null => measured == x,
        });

    // CR 107.3: X is nonnegative, but a creature's current P/T can be negative.
    internal (long Min, long Max) Bounds(int value) => AtLeast switch
    {
        true => (0, (long)value - (Strict ? 1 : 0)),
        false => ((long)value + (Strict ? 1 : 0), int.MaxValue),
        null => (value, value),
    };

    internal static AnnouncedXComparison? Of(Selector filter) => filter switch
    {
        AnnouncedXSelector typed => typed.Comparison,
        DescribedSelector legacy => legacy.Comparison,
        SpellSelector { Filter: ObjectFilter.SpellManaValue { Value: null, AtLeast: var direction } } =>
            new AnnouncedXComparison(XMeasuredBy.ManaValue, direction, Strict: false),
        _ => null,
    };
}
