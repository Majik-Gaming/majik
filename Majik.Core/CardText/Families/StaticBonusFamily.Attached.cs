using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

// What a line gives beside plain keywords: ward with a generic price and one protection quality on the attached creature
// (CR 613.1f, 702.16g, 702.21a), and exalted on a group (CR 702.83a).
public sealed partial class StaticBonusFamily
{
    private const string Ward = "Ward";
    private const string ExaltedKeyword = "exalted";

    [GeneratedRegex(@"^[Ww]ard \{([1-9]\d?)\}$", RegexOptions.CultureInvariant)]
    private static partial Regex WardItem();

    internal static bool IsGroupKeyword(string item) => item == ExaltedKeyword || IsAttachedKeyword(item);

    // An item of an attached line: the printed words, in the case the middle of a sentence gives them.
    internal static bool IsAttachedKeyword(string item) =>
        IsReadKeyword(item) || WardItem().IsMatch(item) || ProtectionItem(item) is not null;

    private static ProtectionGrantDef? ProtectionItem(string item) =>
        item.StartsWith(ProtectionFrom, StringComparison.OrdinalIgnoreCase)
            ? ProtectionGrantDef.Read(item[ProtectionFrom.Length..]) : null;

    private static bool NeedsItsOwnRecord(string item) => WardItem().IsMatch(item) || ProtectionItem(item) is not null;

    private static AbilityDef Given(string item) =>
        WardItem().Match(item) is { Success: true } ward
            ? new AbilityDef.Keyword(Ward) { Value = Number(ward.Groups[1].Value) }
            : ProtectionItem(item) ?? (AbilityDef)new AbilityDef.Keyword(item);

    private static string GivenSource(string item) =>
        WardItem().Match(item) is { Success: true } ward
            ? $"new AbilityDef.Keyword({DefinitionLiterals.Literal(Ward)}) {{ Value = {DefinitionLiterals.Number(Number(ward.Groups[1].Value))} }}"
            : ProtectionItem(item) is { } protection
                ? $"new ProtectionGrantDef({DefinitionLiterals.Literal(protection.Text)})"
                : $"new AbilityDef.Keyword({DefinitionLiterals.Literal(item)})";

    private static string AbilityAdditionSource(ImmutableArray<string> items) =>
        items.Any(NeedsItsOwnRecord)
            ? $"Add({string.Join(", ", items.Select(GivenSource))})"
            : $"AddKeywords({string.Join(", ", items.Select(DefinitionLiterals.Literal))})";

    // The item a given ability reads as, or null for one no line of this family gives.
    private static string? ItemOf(AbilityDef ability) => ability switch
    {
        AbilityDef.Keyword { Name: Ward, Value: > 0 and < 100 } ward when ward.Equals(new AbilityDef.Keyword(Ward) { Value = ward.Value })
            => $"ward {{{ward.Value}}}",
        AbilityDef.Keyword { Value: null } keyword when IsReadKeyword(SliceInfo.Lower(keyword.Name))
            && keyword.Equals(new AbilityDef.Keyword(keyword.Name)) => keyword.Name,
        ProtectionGrantDef protection => ProtectionFrom + protection.Text,
        _ => null,
    };
}
