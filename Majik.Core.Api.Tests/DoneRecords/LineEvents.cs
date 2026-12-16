using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.DoneRecords;

internal enum TriggerVerb { Enters, Dies, Leaves, Attacks, Blocks, Casts, Draws }

/// <summary>One event a triggered line watches (CR 603.2): what happens, and whether it happens to the source.</summary>
internal readonly record struct LineEvent(TriggerVerb Verb, bool Self);

/// <summary>The events a printed triggered line names, and those a firing in a game answered.</summary>
/// <param name="Alternatives">The events of the line's own trigger condition. One ability may watch several
/// (CR 603.2), built as one registration or as one for each: a game must depend on every one of them.</param>
/// <param name="Later">Events known to be created on resolution (CR 603.7a). A registration a game
/// depends on for one belongs to the line, but none is required on the original card.</param>
internal sealed record LineEvents(IReadOnlyList<LineEvent> Alternatives, IReadOnlyList<LineEvent> Later)
{
    private static readonly Regex Clause = new(@"(?:^|\. |— )(?:When|Whenever|At the beginning of) (?<clause>[^,]+),",
        RegexOptions.CultureInvariant);

    private static readonly Regex Joined = new(@"\s(?:and|or) when(?:ever)?\s", RegexOptions.CultureInvariant);

    private static readonly Regex Verb = new(@"\b(enters|dies|leaves|attacks|blocks|casts?|draws?)\b",
        RegexOptions.CultureInvariant);

    /// <summary>True when more than one event is named, so a registration alone no longer shows the line.</summary>
    internal bool NamesSeveral => Alternatives.Count + Later.Count > 1;

    /// <param name="text">The line with its self references written "~".</param>
    /// <returns>Null if separate trigger sentences cannot be distinguished by the observed events.</returns>
    internal static LineEvents? Of(string text)
    {
        // A quoted ability belongs to the object receiving it. A paragraph can contain linked triggers
        // (CR 603.11), so a second sentence alone is no evidence of a delayed instruction.
        var unquoted = text.Contains('"') ? LineSplitter.OwnAbilityText(text) : text;
        var clauses = Clause.Matches(unquoted).Select(match => In(match.Groups["clause"].Value)).ToArray();
        if (clauses.Length == 0) return new([], []);
        if (clauses.Length == 1) return new(clauses[0], []);

        // The sacrifice refers to the creature the entry effect just put into play and attached to.
        // That effect must resolve to create the leave trigger (CR 603.7a).
        if (clauses.Length == 2 && text.StartsWith("When ~ enters, if it's on the battlefield, ", StringComparison.Ordinal)
            && text.EndsWith("attach ~ to it. When ~ leaves the battlefield, that creature's controller sacrifices it.",
                StringComparison.Ordinal))
            return new(clauses[0], clauses[1]);

        var required = clauses.SelectMany(events => events).ToArray();
        if (clauses.Any(events => events.Length == 0) || required.Distinct().Count() != required.Length)
            return null;
        return new(required, []);
    }

    private static LineEvent[] In(string clause) => (
        from part in Joined.Split(clause)
        let self = part.StartsWith('~')
        from match in Verb.Matches(part)
        let verb = match.Value switch
        {
            "enters" => TriggerVerb.Enters,
            "dies" => TriggerVerb.Dies,
            "leaves" => TriggerVerb.Leaves,
            "attacks" => TriggerVerb.Attacks,
            "blocks" => TriggerVerb.Blocks,
            "cast" or "casts" => TriggerVerb.Casts,
            _ => TriggerVerb.Draws,
        }
        select new LineEvent(verb, self && verb is not (TriggerVerb.Casts or TriggerVerb.Draws))).Distinct().ToArray();

    /// <summary>What <paramref name="e"/> was to the ability of <paramref name="source"/> that it fired.</summary>
    internal static IReadOnlyList<LineEvent> Answered(GameEvent e, object source)
    {
        LineEvent Of(TriggerVerb verb, object subject) => new(verb, ReferenceEquals(subject, source));
        return e switch
        {
            CardMovedEvent { ToZone: ZoneType.Battlefield } move => [Of(TriggerVerb.Enters, move.ArrivedCard)],
            CardMovedEvent { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Graveyard } move =>
                [Of(TriggerVerb.Dies, move.DepartedCard), Of(TriggerVerb.Leaves, move.DepartedCard)],
            CardMovedEvent { FromZone: ZoneType.Battlefield } move => [Of(TriggerVerb.Leaves, move.DepartedCard)],
            CreatureAttacksEvent attack => [Of(TriggerVerb.Attacks, attack.Attacker)],
            CreatureBlocksEvent block => [Of(TriggerVerb.Blocks, block.Blocker)],
            SpellCastEvent => [new LineEvent(TriggerVerb.Casts, false)],
            CardDrawnEvent => [new LineEvent(TriggerVerb.Draws, false)],
            _ => [],
        };
    }
}
