using System.Buffers;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    private static readonly Regex GroupBonusShape = new(
        @"^(?<subject>.+?) (?<also>also )?(?:gets? (?<additional>an additional )?(?<power>[+-][0-9]+)/(?<toughness>[+-][0-9]+)(?: and ha(?:ve|s) (?<gets>[A-Za-z0-9 ,{}\-]+))?|ha(?:ve|s) (?<has>[A-Za-z0-9 ,{}\-]+))\.$",
        RegexOptions.CultureInvariant);

    internal static Match MatchGroupBonus(string text) => MayBeGroupBonus(text) ? GroupBonusShape.Match(text) : Match.Empty;

    // Every family is asked every line, so what the shape needs at its end is tested first: a number after "get", or a
    // verb of having with nothing but small letters, spaces and commas behind it.
    private static bool MayBeGroupBonus(string text)
    {
        if (text.Length < 2 || text[^1] != '.') return false;
        var words = text.AsSpan(0, text.Length - 1);
        if (char.IsAsciiDigit(words[^1]))
            return words.Contains(" get ", StringComparison.Ordinal) || words.Contains(" gets ", StringComparison.Ordinal);
        if (words[^1] == '}')
            return words.Contains(" ward {", StringComparison.Ordinal);
        var list = words[(words.LastIndexOfAnyExcept(KeywordListCharacters) + 1)..];
        return list.Contains(" has ", StringComparison.Ordinal) || list.Contains(" have ", StringComparison.Ordinal)
            || words.Contains("protection from ", StringComparison.Ordinal);
    }

    private static readonly SearchValues<char> KeywordListCharacters = SearchValues.Create("abcdefghijklmnopqrstuvwxyz ,");

    internal static (Change? Size, ImmutableArray<string> Keywords)? ReadGroupParts(Match match, Func<string, bool>? reads = null)
    {
        var size = ReadChange(match);
        if (match.Groups["power"].Success && size is null) return null;
        var text = match.Groups["gets"].Success ? match.Groups["gets"].Value : match.Groups["has"].Value;
        if (text.Length == 0) return (size, []);
        return StaticBonusFamily.KeywordsOf(text, reads) is { } keywords ? (size, keywords) : null;
    }

    internal sealed record GroupBonus(ZoneSelector Members, ObjectFilter? Condition, Change? Size,
        ImmutableArray<string> Keywords, string Printed);

    // Add a condition here when a new group clause has a different actor or needs a new live read.
    private static bool IsGroupCondition(ConditionDef condition) =>
        condition is ConditionDef.YourTurn or ConditionDef.StaticStatus or ConditionDef.SourceTapState or ConditionDef.HasAttached
            or ConditionDef.YouControl or ConditionDef.YouControlAtLeast or ConditionDef.GraveyardCount
        || AsksOnlyPlayerFacts(condition);

    internal static GroupBonus? ReadGroupBonus(string line)
    {
        if (!TryStripLabel(line, out var body, out var label)) return null;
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
        if (MatchGroupBonus(body) is not { Success: true } match || ReadGroupParts(match, StaticBonusFamily.IsGroupKeyword) is not { } parts) return null;
        var (size, keywords) = parts;
        var subject = match.Groups["subject"].Value;
        var witness = subject == "that creature" && guard is { Placement: Placement.First };
        var each = witness || subject.StartsWith("Each ", StringComparison.OrdinalIgnoreCase);
        var noun = each ? subject[5..] : subject;
        var filter = witness ? ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl
            : AffectedGroupFamily.ReadLiveDeclarationGroup(noun, each);
        if (filter is null) return null;

        if (!StaticBonusFamily.GroupTerms.Reads(filter, !keywords.IsEmpty)) return null;

        ObjectFilter? condition = null;
        if (witness)
        {
            if (ReadCondition(guard!.Value.Words, null) is not ConditionDef.YouControlExactlyOne
                { Filter: ObjectFilter.HasCardType { Type: CardType.Creature } } one) return null;
            condition = one.AsFilter();
        }
        else if (guard is { } when)
        {
            if (when.Placement == Placement.Last && each && RecipientStatus(when.Words) is { } status)
                filter &= status;
            else if ((condition = ReadGroupCondition(when.Words)) is null)
                return null;
        }

        var also = match.Groups["also"].Value;
        var bonus = PrintBonus(size?.ToString(), keywords, plural: !each, additional: match.Groups["additional"].Success);
        var written = $"{subject} {also}{bonus}";
        if (written + "." != body) return null;
        var printed = WithLabel(guard is { } read ? read.Print(written, ".") : written + ".", label);
        return new((ZoneSelector)Selector.Permanents(filter), condition, size, keywords, printed);
    }

    private static ObjectFilter? ReadGroupCondition(string words)
    {
        if (ReadCondition(words, null) is not { } condition || !IsGroupCondition(condition)) return null;
        var filter = condition.AsFilter();
        const CharacteristicSet later = CharacteristicSet.Power | CharacteristicSet.Toughness
            | CharacteristicSet.Abilities | CharacteristicSet.Supertypes;
        return LiveDefinition.SupportsStatic(filter) && (filter.Reads & later) == 0 ? filter : null;
    }
}
