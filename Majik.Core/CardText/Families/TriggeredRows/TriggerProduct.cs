using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>What the event of a trigger hands the instruction, beside the controller ("you", CR 603.3a), which every
/// event hands.</summary>
[Flags]
internal enum TriggerOffer
{
    None = 0,

    /// <summary>The permanent the ability is on (CR 201.5), known as it last was if it has left (CR 113.7a).</summary>
    Source = 1,

    /// <summary>The object the event happened to.</summary>
    Object = 2,

    /// <summary>The player the event names ("that player").</summary>
    Player = 4,

    /// <summary>A number the event gives ("that much").</summary>
    Amount = 8,
}

/// <summary>
/// The event side of one row of the triggered product: the exact <see cref="TriggerDef"/> shape, what it offers, and the zone
/// the ability works from. A new event is one file here with its game (<c>TriggerEventGame</c>), and no instruction changes.
/// </summary>
internal abstract class TriggerEventRow : ITriggeredPartition
{
    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    internal abstract TriggerOffer Offers { get; }

    internal virtual ZoneType FunctionsIn => ZoneType.Battlefield;

    /// <summary>No other reader of the family has this event: every frame whose effect is an instruction row's record is the
    /// product's, proved or not.</summary>
    internal virtual bool ReservesRecords => false;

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

    internal virtual TriggerOffer Needs => TriggerOffer.None;

    /// <summary>Whether the effect is this row's record, whatever its values.</summary>
    internal abstract bool Records(EffectDef effect);

    /// <summary>Whether the effect is one the row's games play.</summary>
    internal abstract bool Matches(EffectDef effect);

    /// <summary>Whether "you may" before the effect is proved too (CR 603.5).</summary>
    internal virtual bool MayBeOptional(EffectDef effect) => false;

    internal virtual EffectDef? Read(Phrase phrase, Grammar.Session session) => null;

    // "It" would be the object of the event: the permanent that entered, or a card in the graveyard that no row acts on
    // (CR 400.7).
    protected static bool IsSource(string? words) => !string.Equals(words, "it", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The one product of events and instructions (#352971238): a pair is allowed when the event offers all the instruction
/// needs. A frame whose event is no event row, or whose effect is no instruction row, is in no row and is not claimed.
/// </summary>
internal static class TriggerProduct
{
    internal static ImmutableArray<TriggerEventRow> Events { get; } = TriggeredLinePartition.Discover<TriggerEventRow>();

    internal static ImmutableArray<TriggerInstructionRow> Instructions { get; } =
        TriggeredLinePartition.Discover<TriggerInstructionRow>();

    internal static bool Allows(TriggerEventRow on, TriggerInstructionRow then) => (then.Needs & ~on.Offers) == 0;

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

    /// <summary>The words a row reads for itself, or null for any other words.</summary>
    internal static EffectDef? ReadOwnWords(Phrase phrase, Grammar.Session session)
    {
        foreach (var row in Instructions)
            if (row.Read(phrase, session) is { } read) return read;
        return null;
    }
}
