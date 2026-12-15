using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Simulation;

/// <summary>
/// Result of <see cref="GameStateCloner.Clone"/>: cloned players plus the
/// remap tables the sandbox builder needs to re-link subsystems.
/// </summary>
public sealed class ClonedGame
{
    public required IReadOnlyList<Player> Players { get; init; }
    private IReadOnlyDictionary<Player, Player> _playerMap = null!;
    public required IReadOnlyDictionary<Player, Player> PlayerMap
    {
        get => _playerMap;
        init => _playerMap = value;
    }
    private IReadOnlyDictionary<Guid, ICard> _cardMap = null!;

    /// <summary>The copy's cards by id. A copy's card has the id of the card it is a copy of, except in a copy made
    /// for one seat, whose ids are its own: <see cref="SeatForkHandles"/> says which card each stands for.</summary>
    public required IReadOnlyDictionary<Guid, ICard> CardMap { get => _cardMap; init => _cardMap = value; }

    /// <summary>
    /// The game's own stack when explicitly selected, or null when no stack was supplied.
    /// A spell without an executable program remains available for inspection.
    /// </summary>
    public Majik.Core.Stack.Stack? Stack { get; init; }

    /// <summary>
    /// The copy's own stack and triggered-ability manager, whose reports this copy reads (#6048):
    /// what a copy could not carry is kept on the services of the copy, so that a copy made of this
    /// one, with or without an executable object for it, keeps the report.
    /// </summary>
    internal Majik.Core.Stack.Stack? CopyStack { get; set; }

    /// <inheritdoc cref="CopyStack"/>
    internal Majik.Core.Abilities.TriggerManager? CopyTriggers { get; set; }

    /// <summary>Stack entries of the copied game that the copy does not carry as they were, in
    /// source order (bottom first). The stack the caller supplied reports spells, activations and
    /// triggered abilities; the seated stack, when none was supplied, reports every entry it did not
    /// carry, with its entry id, whether or not <see cref="Stack"/> is a view of it.</summary>
    public ImmutableArray<StackCopyIssue> StackCopyIssues => (CopyStack ?? Stack)?.CopyIssues ?? [];

    /// <summary>The number of distinct affected stack occurrences.</summary>
    public int IncompleteStackEntryCount => StackCopyIssues.Length;

    /// <summary>
    /// Triggered abilities of the copied game that were not on its stack and that the copy does not
    /// carry: waiting for the stack, being put on it (a decision of that operation was open when
    /// the game was copied), or resolving. Waiting ones come first, in their order in the game they
    /// were first lost from. Nothing here is executable in the copy (CR 603.3, 603.3b, 608.2).
    /// </summary>
    public ImmutableArray<TriggerOccurrenceIssue> OccurrenceIssues => CopyTriggers?.CopyIssues ?? [];

    /// <summary>Whether the copy holds everything the copied game held that this copy path knows:
    /// no stack entry and no triggered-ability occurrence was left out. A copy that is not complete
    /// plays on as if what it lost never happens; one made from a supplied stack is refused by
    /// <see cref="SandboxGame.Driver"/> (#6048, #5533).</summary>
    public bool IsComplete => StackCopyIssues.IsEmpty && OccurrenceIssues.IsEmpty;

    /// <summary>
    /// Cloned per-turn tally (the copy's own <c>GameServices.TurnState</c>),
    /// or null if no live TurnState was provided.
    /// </summary>
    public TurnState? TurnState { get; init; }

    /// <summary>
    /// The copy's own <see cref="ContinuousEffectsService"/>,
    /// containing the effects in force in the copied game (#5822,
    /// <see cref="StandingRegistrations"/>).
    /// Null when no battlefield permanent had a service and the source game had no registered effects.
    /// All cloned battlefield permanents have their
    /// <see cref="Majik.Core.Cards.Permanent.ActiveEffects"/> pointed at this
    /// service so anthems / lords apply correctly in the search sandbox.
    /// </summary>
    public ContinuousEffectsService? Effects { get; internal set; }

    /// <summary>The copied cards' entries while on the battlefield, still the
    /// live ones, for <see cref="StandingRegistrations"/> to bind.</summary>
    internal IReadOnlyList<(Card Card, Cards.BattlefieldRegistrations.Entry Entry)> PendingRegistrations { get; set; } = [];

    public Player PlayerFor(Player original) => PlayerMap[original];

    /// <summary>
    /// #4757 — the copy's card for a card of the copied game: the copied card
    /// with the same id, or the copy's own object for a card that game holds
    /// in no zone (a face-down permanent that has left the battlefield, a
    /// token that has ceased to exist). Never the live card.
    /// </summary>
    internal Card CopyOf(Card live, ObjectRef life) =>
        Rebinder is { } rebinder ? rebinder.CopyOf(live, life) : (Card)CardMap[live.InstanceId];

    // Lookup still accepts the source seat. Keeping the source chair as a
    // dictionary key would give a seat copy a reference back into the game.
    internal void DropSeatCopyInputs(IReadOnlyDictionary<Guid, ICard> cards)
    {
        _cardMap = cards;
        var byId = EqualityComparer<Player>.Create((left, right) => left!.Id == right!.Id, player => player.Id.GetHashCode());
        _playerMap = Players.ToDictionary(player => player, byId);
        PendingRegistrations = [];
        Rebinder = null!;
    }

    /// <summary>
    /// #4757 — what gave this copy its own objects: anything of the copied
    /// game that is carried into the copy after the cards (a record of last
    /// known information, a registered replacement effect) goes through it, so
    /// the copy holds its own object for it, bound to the copy's cards, players
    /// and services.
    /// </summary>
    internal SimRebinder Rebinder { get; set; } = null!;
}

public enum StackCopyKind { Spell, Activation, Trigger, Other }

[Flags]
public enum StackCopyReason
{
    None = 0,
    MissingSpellProgram = 1,
    UnsupportedActivation = 2,
    UnsupportedTrigger = 4,
    UnsupportedType = 8,
    UnmappedOperand = 16,
    /// <summary>An operation of the copied game was open (triggered abilities being put on the stack,
    /// a triggered ability resolving) and cannot be resumed in a copy (#6048, CR 603.3b, 608.2).</summary>
    SuspendedOperation = 32,
}

/// <summary>Where the triggered ability a copy did not carry was in the game it was copied from.</summary>
public enum TriggerOccurrenceLocation
{
    /// <summary>Triggered, and waiting to be put on the stack (CR 603.3).</summary>
    Waiting,
    /// <summary>Being put on the stack: the group it triggered in was taken off the waiting list
    /// and not all of it was on the stack when the game was copied (CR 603.3b, 603.3c, 603.3d).
    /// Reported once for the operation, naming the firing the game was at.</summary>
    Announcing,
    /// <summary>Taken off the stack and resolving (CR 608.2).</summary>
    Resolving,
}

/// <summary>
/// One triggered ability a copy of the game did not carry that was not on a stack (#6048). A
/// stacked one is a <see cref="StackCopyIssue"/>.
/// </summary>
/// <param name="Location">Where it was.</param>
/// <param name="SourceOrdinal">Its zero-based place in the order it was in: the waiting list, or the
/// group being put on the stack, counting what an earlier copy had already left out; a resolving
/// one is where it was on the stack, above every entry.</param>
/// <param name="FiringId">The identity of the firing (<see cref="Majik.Core.Stack.IStackObject.Id"/>).</param>
/// <param name="EntryId">The stack entry it had, when it had been on the stack.</param>
/// <param name="Reasons">Why: <see cref="StackCopyReason.UnsupportedTrigger"/> (no program restores
/// it), <see cref="StackCopyReason.UnsupportedType"/> (not a triggered ability this copy can build),
/// <see cref="StackCopyReason.UnmappedOperand"/> (its source, seat or an operand is not in the
/// copy) or <see cref="StackCopyReason.SuspendedOperation"/>.</param>
public readonly record struct TriggerOccurrenceIssue(
    TriggerOccurrenceLocation Location, int SourceOrdinal, Guid FiringId, Guid? EntryId, StackCopyReason Reasons);

/// <summary>One affected occurrence, with its zero-based position in the original stack, bottom first.</summary>
public readonly record struct StackCopyIssue(
    int SourceOrdinal, Guid EntryId, StackCopyKind Kind, StackCopyReason Reasons);

/// <summary>An explicit stack copy cannot be driven until all its supplied entries are executable
/// and no triggered ability was left out of it.</summary>
public sealed class IncompleteStackCopyException(
    ImmutableArray<StackCopyIssue> issues, ImmutableArray<TriggerOccurrenceIssue> occurrences)
    : InvalidOperationException(
        $"Cannot drive a simulation with {issues.Length} incomplete stack entries and {occurrences.Length} incomplete triggered abilities.")
{
    public IncompleteStackCopyException(ImmutableArray<StackCopyIssue> issues) : this(issues, []) { }

    public ImmutableArray<StackCopyIssue> Issues { get; } = issues;

    /// <summary>Triggered abilities that were waiting, being put on the stack or resolving.</summary>
    public ImmutableArray<TriggerOccurrenceIssue> Occurrences { get; } = occurrences;
}
