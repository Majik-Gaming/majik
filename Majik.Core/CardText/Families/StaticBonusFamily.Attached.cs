using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

// Printed static grants keep each keyword's own price or qualities (CR 613.1f, 702.16g, 702.21a).
public sealed partial class StaticBonusFamily
{
    private const string Ward = "Ward";

    [GeneratedRegex(@"^[Ww]ard \{([1-9]\d?)\}$", RegexOptions.CultureInvariant)]
    private static partial Regex WardItem();

    internal static bool IsGroupKeyword(string item) => IsAttachedKeyword(item);

    // An item of an attached line: the printed words, in the case the middle of a sentence gives them.
    internal static bool IsAttachedKeyword(string item) =>
        IsReadKeyword(item) || KeywordGrants.Has(SliceInfo.Sentence(item), KeywordGrants.Use.Static) || WardItem().IsMatch(item) || !ProtectionItems(item).IsEmpty;

    internal static ImmutableArray<ProtectionGrantDef> ProtectionItems(string item)
    {
        if (!item.StartsWith(ProtectionFrom, StringComparison.OrdinalIgnoreCase)) return [];
        var words = item[ProtectionFrom.Length..];
        if (ProtectionGrantDef.Read(words) is { } single) return [single];
        var pair = ReadPair(words, AndFrom);
        return pair.IsDefault ? [] : pair;
    }

    private static bool NeedsItsOwnRecord(string item) => WardItem().IsMatch(item) || !ProtectionItems(item).IsEmpty;

    internal static IEnumerable<AbilityDef> Given(string item)
    {
        if (WardItem().Match(item) is { Success: true } ward)
            return [new AbilityDef.Keyword(Ward) { Value = Number(ward.Groups[1].Value) }];
        var protections = ProtectionItems(item);
        return protections.IsEmpty ? [new AbilityDef.Keyword(item)] : protections;
    }

    internal static string? GivenSource(AbilityDef ability) => ability switch
    {
        AbilityDef.Keyword { Name: Ward, Value: int price } when ItemOf(ability) is not null =>
            $"new AbilityDef.Keyword({DefinitionLiterals.Literal(Ward)}) {{ Value = {DefinitionLiterals.Number(price)} }}",
        ProtectionGrantDef protection => $"new ProtectionGrantDef({DefinitionLiterals.Literal(protection.Text)})",
        AbilityDef.Keyword keyword when ItemOf(keyword) is not null =>
            $"new AbilityDef.Keyword({DefinitionLiterals.Literal(keyword.Name)})",
        _ => null,
    };

    private static string AbilityAdditionSource(ImmutableArray<string> items) =>
        items.Any(NeedsItsOwnRecord)
            ? $"Add({string.Join(", ", items.SelectMany(Given).Select(GivenSource))})"
            : $"AddKeywords({string.Join(", ", items.Select(DefinitionLiterals.Literal))})";

    // The item a given ability reads as, or null for one no line of this family gives.
    private static string? ItemOf(AbilityDef ability) => ability switch
    {
        AbilityDef.Keyword { Name: Ward, Value: > 0 and < 100 } ward when ward.Equals(new AbilityDef.Keyword(Ward) { Value = ward.Value })
            => $"ward {{{ward.Value}}}",
        AbilityDef.Keyword { Value: null } keyword when IsAttachedKeyword(SliceInfo.Lower(keyword.Name))
            && keyword.Equals(new AbilityDef.Keyword(keyword.Name)) => keyword.Name,
        ProtectionGrantDef protection => ProtectionFrom + protection.Text,
        _ => null,
    };
}
