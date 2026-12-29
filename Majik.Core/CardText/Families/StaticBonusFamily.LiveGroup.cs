using Majik.Core.CardData;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    private const string LiveGroupPrefix = "group-clause ";

    private LineReading? ReadLiveGroup(string line, CardEntity card)
    {
        if (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")
            || !(line.Contains(" get", StringComparison.Ordinal) || line.Contains(" ha", StringComparison.Ordinal))) return null;
        string? printedSelf = null;
        var marked = SelfReference.MarkNames(line, card, (name, _) =>
        {
            printedSelf = name;
            return OwnName;
        });
        if (StaticClause.ReadGroupBonus(marked) is not { } clause || clause.Printed != marked) return null;
        var writer = new DefinitionSourceWriter(card.Name);
        var selected = (ZoneSelector)StaticClause.Affects(clause.Members, clause.Condition);
        if (WriteLiveGroupFilter(selected.Filter, !clause.Keywords.IsEmpty, writer) is null) return null;

        // A record separates proofs by commas. The clause retains its punctuation and ability word.
        var reading = new LineReading(Name, LiveGroupPrefix + marked.Replace(",", "%2C", StringComparison.Ordinal), Self: printedSelf);
        return PrintLine(reading) == line ? reading : null;
    }

    private static StaticClause.GroupBonus? ParseLiveGroup(string parameters) =>
        StaticClause.ReadGroupBonus(parameters[LiveGroupPrefix.Length..].Replace("%2C", ",", StringComparison.Ordinal));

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
