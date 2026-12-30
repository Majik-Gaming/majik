using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    internal const string LiveGroupPrefix = "group-clause ";

    private LineReading? ReadLiveGroup(string line, CardEntity card)
    {
        if (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")
            || BlessedSubtypeBonusFamily.ReadsClause(line, card)) return null;
        var first = card.Name.AsSpan();
        var end = first.IndexOfAny(' ', ',');
        if (end > 0) first = first[..end];
        // On a single face, the full name and its short forms begin with the same first word.
        var (marked, printedSelf) = card.Faces.Count != 0 || line.AsSpan().Contains(first, StringComparison.Ordinal)
            ? MarkLiveGroupName(line, card) : (line, null);
        if (marked.StartsWith("When ", StringComparison.Ordinal) || marked.StartsWith("Whenever ", StringComparison.Ordinal)
            || marked.Contains(':')) return null;
        if (marked.Contains(". As long as ", StringComparison.Ordinal)
            && StaticClause.ReadChosenContinuation(marked) is not null && HasItsChoice(card, marked))
            return new LineReading(Name, LiveGroupPrefix + marked.Replace(",", "%2C", StringComparison.Ordinal), Self: printedSelf);
        if (StaticClause.ReadGroupBonus(marked) is not { } clause || clause.Printed != marked
            || !HasItsChoice(card, marked)) return null;
        var writer = new DefinitionSourceWriter(card.Name);
        var selected = (ZoneSelector)StaticClause.Affects(clause.Members, clause.Condition);
        if (WriteLiveGroupFilter(selected.Filter, !clause.Keywords.IsEmpty, writer) is null) return null;

        // A record separates proofs by commas. The clause retains its punctuation and ability word.
        var reading = new LineReading(Name, LiveGroupPrefix + marked.Replace(",", "%2C", StringComparison.Ordinal), Self: printedSelf);
        return clause.Printed.Replace(OwnName, printedSelf ?? OwnName, StringComparison.Ordinal) == line ? reading : null;
    }

    // CR 607.2d: "of the chosen type" or "of the chosen color" reads the choice another line of this card makes.
    private static bool HasItsChoice(CardEntity card, string line) =>
        (!line.Contains(AffectedGroupFamily.OfTheChosenType, StringComparison.Ordinal)
            || AsEntersChoiceFamily.ChoosesOnce(card, AsEntersChoiceFamily.CreatureTypeWords))
        && (!line.Contains(AffectedGroupFamily.OfTheChosenColor, StringComparison.Ordinal)
            || AsEntersChoiceFamily.ChoosesOnce(card, AsEntersChoiceFamily.ColorWords));

    private static (string Marked, string? PrintedSelf) MarkLiveGroupName(string line, CardEntity card)
    {
        string? printedSelf = null;
        var marked = SelfReference.MarkNames(line, card, (name, _) =>
        {
            printedSelf = name;
            return OwnName;
        });
        return (marked, printedSelf);
    }

    internal static string LiveGroupWords(string parameters) =>
        parameters[LiveGroupPrefix.Length..].Replace("%2C", ",", StringComparison.Ordinal);

    private static StaticClause.GroupBonus? ParseLiveGroup(string parameters)
    {
        var line = LiveGroupWords(parameters);
        return StaticClause.ReadGroupBonus(line) ?? StaticClause.ReadChosenContinuation(line)?.First;
    }

    private static AbilitySourceCall? WriteGuardedGroup(GroupBonusWithConditionalKeywordsDef group, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        if (WriteLiveGroupFilter(group.Members, grantsKeywords: true, writer) is not { } members
            || writer.Filter(group.Guard) is not { } guard
            || !group.Keywords.All(keyword => keyword.Value is null && IsReadKeyword(SliceInfo.Lower(keyword.Name)))) return null;
        var keywords = string.Join(", ", group.Keywords.Select(keyword => $"new AbilityDef.Keyword({DefinitionLiterals.Literal(keyword.Name)})"));
        return AbilitySourceCall.Needing($"WithAbility(new GroupBonusWithConditionalKeywordsDef({members}, "
            + $"{DefinitionLiterals.Number(group.Power)}, {DefinitionLiterals.Number(group.Toughness)}, {guard}, Seq.Of({keywords})))",
            ["Majik.Core.Definitions", "Majik.Core.Layers", .. writer.Namespaces]);
    }

    private static string? WriteLiveGroupFilter(ObjectFilter filter, bool grantsKeywords, DefinitionSourceWriter writer)
    {
        if (filter is not ObjectFilter.And(ObjectFilter.SourceMatches(var condition), var members))
            return GroupTerms.Reads(filter, grantsKeywords) ? writer.Filter(filter) : null;
        // The reader for a grant from a recent entrant retains its own writer.
        if (condition is ObjectFilter.EnteredThisTurn || !GroupTerms.Reads(members, grantsKeywords)) return null;
        var guard = ConditionalCombatRestrictionFamily.WriteFilter(condition, writer) ?? writer.Filter(condition);
        return guard is not null && writer.Filter(members) is { } group ? $"(new ObjectFilter.SourceMatches({guard}) & {group})" : null;
    }
}
