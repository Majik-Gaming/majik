using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Majik.Core.Layers;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    private static readonly Regex GroupBonusShape = new(
        @"^(?<subject>.+?) (?<also>also )?(?:gets? (?<additional>an additional )?(?<power>[+-][0-9]+)/(?<toughness>[+-][0-9]+)(?: and ha(?:ve|s) (?<gets>[a-z ,]+))?|ha(?:ve|s) (?<has>[a-z ,]+))\.$",
        RegexOptions.CultureInvariant);

    internal static Match MatchGroupBonus(string text) => GroupBonusShape.Match(text);

    internal static (Change? Size, ImmutableArray<string> Keywords)? ReadGroupParts(Match match)
    {
        var size = ReadChange(match);
        if (match.Groups["power"].Success && size is null) return null;
        var text = match.Groups["gets"].Success ? match.Groups["gets"].Value : match.Groups["has"].Value;
        if (text.Length == 0) return (size, []);
        return StaticBonusFamily.KeywordsOf(text) is { } keywords ? (size, keywords) : null;
    }

    internal sealed record GroupBonus(ZoneSelector Members, ObjectFilter? Condition, Change? Size,
        ImmutableArray<string> Keywords, string Printed);

    // Add a condition adapter here when a new group clause has a different actor or needs a new live read.
    private static readonly Func<string, ConditionDef?>[] GroupConditions = [ReadSourceGroupCondition];

    private static ConditionDef? ReadSourceGroupCondition(string words) => ReadCondition(words, null) switch
    {
        (ConditionDef.YourTurn or ConditionDef.StaticStatus or ConditionDef.SourceTapState or ConditionDef.HasAttached
            or ConditionDef.YouControl or ConditionDef.YouControlAtLeast or ConditionDef.GraveyardCount) and var condition => condition,
        _ => null,
    };

    internal static GroupBonus? ReadGroupBonus(string line)
    {
        var label = Label(line);
        var body = label is null ? line : line[(label.Length + WordDash.Length)..];
        if (label is not null && ActivatedFrameFamily.IsRulesWord(label) && !ActivatedFrameFamily.IsAbilityWord(label)) return null;
        if (!MayHaveGuard(body)) return ReadGroupBody(body, null, label);

        GroupBonus? found = null;
        foreach (var (guard, rest) in SplitGuard(body))
        {
            if (ReadGroupBody(rest, guard, label) is not { } reading) continue;
            if (found is not null) return null;
            found = reading;
        }
        return found;
    }

    private static GroupBonus? ReadGroupBody(string body, Guard? guard, string? label)
    {
        if (MatchGroupBonus(body) is not { Success: true } match || ReadGroupParts(match) is not { } parts) return null;
        var (size, keywords) = parts;
        var subject = match.Groups["subject"].Value;
        var each = subject.StartsWith("Each ", StringComparison.OrdinalIgnoreCase);
        var noun = each ? subject[5..] : subject;
        if (AffectedGroupFamily.ReadLiveDeclarationGroup(noun, each) is not { } filter) return null;

        if (!StaticBonusFamily.GroupTerms.Reads(filter, !keywords.IsEmpty)) return null;

        ObjectFilter? condition = null;
        if (guard is { } when && (condition = ReadGroupCondition(when.Words)) is null) return null;

        var also = match.Groups["also"].Value;
        var bonus = PrintBonus(size?.ToString(), keywords, plural: !each, additional: match.Groups["additional"].Success);
        var written = $"{subject} {also}{bonus}";
        if (written + "." != body) return null;
        var printed = WithLabel(guard is { } read ? read.Print(written, ".") : written + ".", label);
        return new((ZoneSelector)Selector.Permanents(filter), condition, size, keywords, printed);
    }

    private static ObjectFilter? ReadGroupCondition(string words)
    {
        foreach (var read in GroupConditions)
        {
            if (read(words) is not { } condition) continue;
            var filter = condition.AsFilter();
            const CharacteristicSet later = CharacteristicSet.Power | CharacteristicSet.Toughness
                | CharacteristicSet.Abilities | CharacteristicSet.Supertypes;
            if (LiveDefinition.Supports(filter) && (filter.Reads & later) == 0) return filter;
        }
        return null;
    }
}
