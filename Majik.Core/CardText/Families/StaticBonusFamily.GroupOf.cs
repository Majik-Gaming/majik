using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A static bonus for any group the shared group reader reads and prints back exactly
/// (<see cref="AffectedGroupFamily.ReadDeclarationGroup"/>): a change of power and toughness, keywords, or both. No group
/// has code of its own. The shapes the older readings hold (one keyword for your creatures, a creature type's bonus, a
/// team bonus) keep their citations; every other one cites the group's printed words, spaces written as "_":
/// <c>of artifact_creatures_you_control +1/+1</c>.
/// </summary>
public sealed partial class StaticBonusFamily
{
    public const string GroupOfPt = "group-of-pt";
    public const string GroupOfLowers = "group-of-lowers-toughness";
    public const string GroupOfKeywords = "group-of-keywords";
    public const string GroupOfPtKeywords = "group-of-pt-keywords";

    private const string Of = "of";

    private static readonly Regex GroupShape = new(
        @"^(?<subject>.+?) (?:get (?<power>[+-]\d+)/(?<toughness>[+-]\d+)(?: and have (?<gets>[a-z ,]+))?|have (?<has>[a-z ,]+))\.$",
        RegexOptions.CultureInvariant);

    private static readonly Regex GroupParameters = new(
        @"^of (?<group>[A-Za-z0-9_'+/\-]+)(?: (?<power>[+-]\d+)/(?<toughness>[+-]\d+))?(?: (?<keywords>[a-z ]+(?:\|[a-z ]+)*))?$",
        RegexOptions.CultureInvariant);

    private LineReading? ReadGroupOf(string line, CardEntity card)
    {
        if (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")
            || GroupShape.Match(line) is not { Success: true } m
            || AffectedGroupFamily.ReadDeclarationGroup(m.Groups["subject"].Value) is not { } group
            || AffectedGroupFamily.PrintDeclarationGroup(group.Filter) is not { } phrase) return null;

        var keywordText = m.Groups["gets"].Success ? m.Groups["gets"].Value : m.Groups["has"].Success ? m.Groups["has"].Value : null;
        ImmutableArray<string> keywords = [];
        if (keywordText is not null)
        {
            if (KeywordsOf(keywordText) is not { } read) return null;
            keywords = read;
        }
        (int, int)? change = null;
        if (m.Groups["power"].Success)
        {
            if (BonusNumber(m.Groups["power"].Value) is not { } power
                || BonusNumber(m.Groups["toughness"].Value) is not { } toughness) return null;
            change = (power, toughness);
        }
        var reading = new LineReading(Name, Cite($"{Of} {phrase.Replace(' ', '_')}", change, keywords));
        return PrintLine(reading) == line ? reading : null;
    }

    private static Parts? ParseGroupOf(string parameters)
    {
        if (GroupParameters.Match(parameters) is not { Success: true } m) return null;
        var phrase = m.Groups["group"].Value.Replace('_', ' ');
        if (AffectedGroupFamily.ReadDeclarationGroup(phrase) is not { } group
            || AffectedGroupFamily.PrintDeclarationGroup(group.Filter) != phrase) return null;
        (int Power, int Toughness)? change = null;
        if (m.Groups["power"].Success)
        {
            if (BonusNumber(m.Groups["power"].Value) is not { } power
                || BonusNumber(m.Groups["toughness"].Value) is not { } toughness) return null;
            change = (power, toughness);
        }
        ImmutableArray<string> keywords = [];
        if (m.Groups["keywords"].Success)
        {
            var items = m.Groups["keywords"].Value.Split('|');
            if (items.Any(item => !IsReadKeyword(item)) || items.Distinct(StringComparer.Ordinal).Count() != items.Length) return null;
            keywords = [.. items];
        }
        // A group the definition writer cannot spell is not read: its card could not be written.
        if (change is null && keywords.IsEmpty || !GroupTerms.Reads(group.Filter, keywords.Length > 0)
            || TargetSpecSource.WriteFilter(group.Filter) is null) return null;
        // One citation for a shape: what an older reading holds is that reading's.
        if (OlderShape(group, change, keywords)) return null;
        return new Parts(Of, change, keywords, ExcludesSource: GroupTerms.Has(group.Filter, ObjectFilter.Other), Group: group);
    }

    private static int? BonusNumber(string printed) =>
        int.TryParse(printed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static bool OlderShape(ZoneSelector group, (int Power, int Toughness)? change, ImmutableArray<string> keywords)
    {
        if (change is null)
            return keywords.Length == 1 && (group == ControlledGroup || group == OtherControlledGroup || group == AttackingGroup);
        return keywords.IsEmpty && change is { Power: >= 0, Toughness: >= 0 }
            && (group == ControlledGroup || SubtypeGroupOf(group) is not null);
    }

    private static string? PrintGroupOf(Parts parts)
    {
        if (parts.Group is not { } group || AffectedGroupFamily.PrintDeclarationGroup(group.Filter) is not { } phrase) return null;
        var subject = SliceInfo.Sentence(phrase);
        var keywords = parts.Keywords.IsEmpty ? null : $"have {List(parts.Keywords)}";
        return (parts.Change, keywords) switch
        {
            (null, null) => null,
            ({ } c, null) => $"{subject} get {Signed(c.Power)}/{Signed(c.Toughness)}.",
            ({ } c, { }) => $"{subject} get {Signed(c.Power)}/{Signed(c.Toughness)} and {keywords}.",
            (null, { }) => $"{subject} {keywords}.",
        };
    }

    // The same effect for the definition the reader makes and the one the writer recognises (CR 611.3a, 613.6).
    private static ContinuousEffectDef GroupEffect(ZoneSelector group, (int Power, int Toughness)? change, IEnumerable<string> keywords)
    {
        List<LayerPart> parts = [];
        if (change is { } c) parts.Add(new LayerPart.PtModify(PtFormula.Of(c.Power, c.Toughness)));
        var names = keywords.ToArray();
        if (names.Length > 0) parts.Add(new LayerPart.Abilities(AbilityChange.AddKeywords(names)));
        return ContinuousEffectDef.Of(group, [.. parts]);
    }

    // The static ability of a group: exactly the effect Define makes from some reading.
    private static AbilitySourceCall? WriteGroup(ContinuousEffectDef effect)
    {
        if (effect.Affects is not ZoneSelector group || effect.Duration != DurationDef.WhileAbilityExists) return null;
        (int Power, int Toughness)? change = null;
        ImmutableArray<string> keywords = [];
        foreach (var part in effect.Parts)
        {
            switch (part)
            {
                case LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } } pt
                    when change is null && keywords.IsEmpty && pt.Equals(new LayerPart.PtModify(PtFormula.Of(p.Value, t.Value))):
                    change = (p.Value, t.Value);
                    break;
                case LayerPart.Abilities { Change: AbilityChange.AddAbilities add } when keywords.IsEmpty && !add.Added.IsDefaultOrEmpty:
                    if (add.Added.Any(a => a is not AbilityDef.Keyword { Value: null } k
                            || !IsReadKeyword(SliceInfo.Lower(k.Name)) || !k.Equals(new AbilityDef.Keyword(k.Name)))) return null;
                    keywords = [.. add.Added.Select(a => ((AbilityDef.Keyword)a).Name)];
                    break;
                default:
                    return null;
            }
        }
        if (change is null && keywords.IsEmpty) return null;
        if (keywords.Distinct(StringComparer.Ordinal).Count() != keywords.Length) return null;
        if (AffectedGroupFamily.PrintDeclarationGroup(group.Filter) is not { } phrase
            || AffectedGroupFamily.ReadDeclarationGroup(phrase) != group
            || !GroupTerms.Reads(group.Filter, !keywords.IsEmpty)
            || TargetSpecSource.WriteFilter(group.Filter) is not { } filter) return null;

        List<string> parts = [];
        if (change is { } c)
            parts.Add($"\n            new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(c.Power)}, {DefinitionLiterals.Number(c.Toughness)}))");
        if (!keywords.IsEmpty)
            parts.Add($"\n            new LayerPart.Abilities(AbilityChange.AddKeywords({string.Join(", ", keywords.Select(DefinitionLiterals.Literal))}))");
        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents({filter}),{string.Join(",", parts)})))",
            ["Majik.Core.Cards.Types", "Majik.Core.Layers", "Majik.Core.Targeting", .. TargetSpecSource.NamespacesOf(filter)]);
    }
}
