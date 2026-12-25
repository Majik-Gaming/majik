using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>What the event of a trigger hands the instruction, beside the controller ("you", CR 603.3a), which every
/// event hands. It is asked of the printed shape, not of the row: one row may hold shapes that hand over different
/// things.</summary>
[Flags]
internal enum TriggerOffer
{
    None = 0,

    /// <summary>The object the ability is on (CR 201.5), known as it last was if it has left (CR 113.7a).</summary>
    Source = 1,

    /// <summary>The source is still a permanent after the event, so it can be changed. Its own death or departure does not
    /// hand this: the card is a new object (CR 400.7).</summary>
    SourcePermanent = 2,

    /// <summary>"It" is the source. Never declared by a row: it is the trigger's own <see cref="TriggerDef.Referent"/>, which
    /// the grammar reads "it" by.</summary>
    It = 4,

    /// <summary>The one object the event happened to. "One or more" has no such object (CR 603.2c).</summary>
    Object = 8,

    /// <summary>The player the event names ("that player").</summary>
    Player = 16,

    /// <summary>A number the event gives ("that much").</summary>
    Amount = 32,

    /// <summary>The player the attack is against ("defending player", CR 508.5).</summary>
    DefendingPlayer = 64,

    /// <summary>The X announced for the spell that became the source (CR 107.3m).</summary>
    AnnouncedX = 128,

    /// <summary>A token the instruction makes is no new event of the kind (CR 603.2). An entry event does not hand this: a
    /// copy could trigger the ability again without end. That is a legal loop and a draw (CR 104.4b), but the engine ends one
    /// only at the cap of <see cref="Game.LoopSafetyNet"/>, which a growing board does not reach in usable time. The need goes
    /// when the engine ends such a loop (project 355280568).</summary>
    Once = 256,

    /// <summary>A new creature token that is no copy is no new event of the kind (CR 111.2, 603.2). An entry that a token
    /// could be does not hand this, for the reason <see cref="Once"/> gives.</summary>
    NewToken = 512,

    /// <summary>A new creature token, which is no land, is no new event of the kind (CR 111.2, 603.2). An event that hands
    /// <see cref="NewToken"/> hands this; a watched land hands it too. Only the "instead" row asks it, so far.</summary>
    NoLandToken = 1024,

    /// <summary>A copy of "this creature" is no new event of the kind: it is no land (CR 707.2). An event that hands
    /// <see cref="Once"/> hands this; a watched land hands it too. Only the "instead" row asks it, so far.</summary>
    NoLandCopy = 2048,
}

/// <summary>
/// The event side of one row of the triggered product: the exact <see cref="TriggerDef"/> shape, what it offers, and the zone
/// the ability works from. A new event is one file here with its game (<c>TriggerEventGame</c>), and no instruction changes.
/// </summary>
internal abstract class TriggerEventRow : ITriggeredPartition
{
    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    /// <summary>What this shape of the row's events hands over. Declare only what an instruction's games read on it.</summary>
    internal abstract TriggerOffer Offers(TriggerDef trigger);

    internal virtual ZoneType FunctionsIn => ZoneType.Battlefield;

    /// <summary>No other reader of the family has this event: every frame whose effect is an instruction row's record is the
    /// product's, proved or not.</summary>
    internal virtual bool ReservesRecords => false;

    /// <summary>The instruction makes this event again for the same ability, so the pair would repeat until it runs out of
    /// what it uses (CR 104.4b). No game plays it, and no line of it is claimed.</summary>
    internal virtual bool Repeats(TriggerDef trigger, EffectDef effect) => false;

    internal abstract bool Matches(TriggerDef trigger);
}

/// <summary>
/// The instruction side of one row: the exact <see cref="EffectDef"/> shape, what it needs from the event, and the words no
/// whole-effect reader of the grammar gives it. A new instruction is one file here with its game
/// (<c>TriggerInstructionGame</c>), and no event changes.
/// </summary>
internal abstract class TriggerInstructionRow : ITriggeredPartition
{
    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    /// <summary>What this effect reads from the event, by its own words (<see cref="Named"/>).</summary>
    internal virtual TriggerOffer Needs(EffectDef effect) => TriggerOffer.None;

    /// <summary>Whether the effect is this row's record, whatever its values.</summary>
    internal abstract bool Records(EffectDef effect);

    /// <summary>Whether the effect is one the row's games play. A target's slot is not asked: <see cref="Takes"/> says how
    /// many targets there are.</summary>
    internal abstract bool Matches(EffectDef effect);

    /// <summary>Whether these are the targets of <paramref name="effect"/> the row's games choose (CR 603.3d). A row without
    /// targets takes none; one target is <see cref="One"/>.</summary>
    internal virtual bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => targets.Count == 0;

    /// <summary>Whether the effect may be one step of a joined instruction (<see cref="JoinedRow"/>): it reads nothing an
    /// earlier step did, and a game joins it.</summary>
    internal virtual bool Joins(EffectDef effect) => OrderedSteps.Independent(effect);

    /// <summary>Whether "you may" before the effect is proved too (CR 603.5).</summary>
    internal virtual bool MayBeOptional(EffectDef effect) => false;

    /// <summary>Whether <see cref="Read"/> takes its own "you may", the choice being part of the record.</summary>
    internal virtual bool SaysItsOwnMay => false;

    /// <summary>The words that follow "you may", for an instruction that changes its verb there ("have it deal").</summary>
    internal virtual string OptionalWords(string words) => words;

    internal virtual EffectDef? Read(Phrase phrase, Grammar.Session session) => null;

    /// <summary>The words <see cref="Read"/> takes, or null when the grammar's own families print the effect.</summary>
    internal virtual string? Render(EffectDef effect, IRenderer renderer) => null;

    /// <summary>One target, or "up to one", in <paramref name="zone"/>. A phrase that names the event ("that player
    /// controls") or another request has another filter or rule, and is not taken.</summary>
    protected static bool One(IReadOnlyList<TargetSpec> targets, ZoneType zone) => targets is
        [{ Min: 0 or 1, Max: 1, Rules: { DistinctFromRequest: null, ControlledByRequest: null }, Filter: ZoneSelector chosen }]
        && chosen.Zone == zone;

    /// <summary>What an effect on the source needs, by the words that name it: "it" is the source only where the event says
    /// so. After another permanent's event "it" is that permanent, or a card in the graveyard (CR 400.7).</summary>
    protected static TriggerOffer Named(string? words, TriggerOffer needed) =>
        string.Equals(words, "it", StringComparison.OrdinalIgnoreCase) ? needed | TriggerOffer.It : needed;

    protected static TriggerOffer Changes(Affected? who) =>
        Named((who as Affected.ThisObject)?.PrintedReference, TriggerOffer.SourcePermanent);
}

/// <summary>
/// A row of the product whose instruction is played on events of its own, by its own games, and on no event row: the
/// shapes that were partitions before the product. Its records keep its id. A slice that adds the event row for one of its
/// events drops that event here.
/// </summary>
internal abstract class TriggerOwnEventRow : ITriggeredPartition
{
    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    /// <summary>The line is read on a creature only.</summary>
    internal virtual bool RequiresCreature => false;

    /// <summary>The shape is this row's, proved or not: it cannot fall through to a broader proof.</summary>
    internal abstract bool Reserves(TriggeredAbilityDef frame);

    /// <summary>The frame is one the row's games play.</summary>
    internal abstract bool Accepts(TriggeredAbilityDef frame);

    /// <summary>The row's frame for the words after the trigger, its comma and any "if" the frame reads as a condition, or
    /// null. A row whose shape the frame's other readers already take reads nothing.</summary>
    internal virtual TriggeredAbilityDef? Read(TriggeredWordsAfter words) => null;

    /// <summary>The words <see cref="Read"/> takes for <paramref name="frame"/>, or null.</summary>
    internal virtual string? Render(TriggeredAbilityDef frame) => null;

    /// <summary>Whether <paramref name="effect"/>, though it starts with "if ", is read whole by the row: a qualification of
    /// the event and no condition of the board (CR 603.4).</summary>
    internal virtual bool ReadsItsOwnIf(string effect) => false;
}

/// <summary>What a row of its own events reads its frame from.</summary>
internal readonly record struct TriggeredWordsAfter(TriggerDef Trigger, string Effect, string? Word, ConditionDef? Condition,
    Phrase Phrase);

/// <summary>
/// The one product of events and instructions (#352971238): a pair is allowed when the event offers all the instruction
/// needs. A frame whose event is no event row, or whose effect is no instruction row, is in no row and is not claimed.
/// </summary>
internal static class TriggerProduct
{
    internal static ImmutableArray<TriggerEventRow> Events { get; } = TriggeredLinePartition.Discover<TriggerEventRow>();

    internal static ImmutableArray<TriggerInstructionRow> Instructions { get; } =
        TriggeredLinePartition.Discover<TriggerInstructionRow>();

    internal static ImmutableArray<TriggerOwnEventRow> OwnEventRows { get; } =
        TriggeredLinePartition.Discover<TriggerOwnEventRow>();

    internal static TriggerOwnEventRow? OwnEventRowOf(TriggeredAbilityDef frame)
    {
        TriggerOwnEventRow? found = null;
        foreach (var row in OwnEventRows)
        {
            if (!row.Reserves(frame)) continue;
            if (found is not null) throw new InvalidOperationException($"Rows '{found.Id}' and '{row.Id}' reserve one frame.");
            found = row;
        }
        return found;
    }

    internal static bool Allows(TriggerEventRow on, TriggerDef trigger, TriggerInstructionRow then, EffectDef effect,
        IReadOnlyList<TargetSpec>? targets = null)
    {
        targets ??= [];
        if (!then.Takes(effect, targets) || on.Repeats(trigger, effect)) return false;
        var offers = on.Offers(trigger)
            | (trigger.Referent is Referent.Source or Referent.DepartedSource ? TriggerOffer.It : TriggerOffer.None);
        if ((offers & TriggerOffer.NewToken) != 0) offers |= TriggerOffer.NoLandToken;
        if ((offers & TriggerOffer.Once) != 0) offers |= TriggerOffer.NoLandCopy;
        return ((then.Needs(effect) | NeedsOf(targets)) & ~offers) == 0;
    }

    // "another target creature" and "target creature blocking this creature" are measured from the source (CR 113.7a).
    private static TriggerOffer NeedsOf(IReadOnlyList<TargetSpec> targets)
    {
        foreach (var target in targets)
            if (target.Filter is DefendingPlayerPermanentSelector)
                return TriggerOffer.DefendingPlayer;
            else if (target.Rules.NotItsSource || target.Filter is ZoneSelector { Filter: var filter } && LiveDefinition.ReadsTheSource(filter))
                return TriggerOffer.Source;
        return TriggerOffer.None;
    }

    internal static TriggerEventRow? EventOf(TriggerDef trigger)
    {
        TriggerEventRow? found = null;
        foreach (var row in Events)
        {
            if (!row.Matches(trigger)) continue;
            if (found is not null) throw new InvalidOperationException($"Event rows '{found.Id}' and '{row.Id}' match one trigger.");
            found = row;
        }
        return found;
    }

    internal static TriggerInstructionRow? InstructionOf(EffectDef effect)
    {
        TriggerInstructionRow? found = null;
        foreach (var row in Instructions)
        {
            if (!row.Matches(effect)) continue;
            if (found is not null)
                throw new InvalidOperationException($"Instruction rows '{found.Id}' and '{row.Id}' match one effect.");
            found = row;
        }
        return found;
    }

    internal static bool IsRecord(EffectDef effect)
    {
        foreach (var row in Instructions)
            if (row.Records(effect)) return true;
        return false;
    }

    /// <summary>The words of an effect its row reads for itself, or null.</summary>
    internal static string? RenderOwnWords(EffectDef effect, IRenderer renderer, bool optional = false) =>
        InstructionOf(effect) is { } row && row.Render(effect, renderer) is { } words
            ? optional ? row.OptionalWords(words) : words : null;

    /// <summary>The words of an effect after "you may" or with it, as a row that says its own may reads them.</summary>
    internal static EffectDef? ReadOwnMay(Phrase phrase, Grammar.Session session) =>
        ReadOwnWords(phrase, session, OwnMayRows);

    /// <summary>The words a row reads for itself, or null for any other words.</summary>
    internal static EffectDef? ReadOwnWords(Phrase phrase, Grammar.Session session) =>
        ReadOwnWords(phrase, session, AllInstructions);

    // Boxed once: the list is the key the rows' reading is held under.
    private static readonly IReadOnlyList<TriggerInstructionRow> AllInstructions = Instructions;
    private static readonly IReadOnlyList<TriggerInstructionRow> OwnMayRows = [.. Instructions.Where(row => row.SaysItsOwnMay)];

    // Each event row's trigger asks for the same words: the rows are asked once a card.
    internal static EffectDef? ReadOwnWords(Phrase phrase, Grammar.Session session,
        IReadOnlyList<TriggerInstructionRow> rows) =>
        session.Once<EffectDef>(rows, NodeKind.Effect, phrase, (asking, _, words) =>
            {
                foreach (var row in rows)
                    if (row.Read(words, asking) is { } read) return read;
                return null;
            });
}
