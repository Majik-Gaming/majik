using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Simulation;

/// <summary>
/// Makes the copy's own object of a firing a <see cref="TriggerProgram"/> restores (#6048): the
/// program builds the ability again for the copy's bearer and seats, with the identity the firing
/// had, and the firing's own values are mapped onto it. One binder serves every route a firing
/// goes into a copy by (waiting, a supplied stack, the seated stack), so they cannot disagree.
/// </summary>
/// <remarks>
/// Nothing here goes through the game's live paths: no event is published, no trigger matched, no
/// target, mode or order asked again, nothing paid, and no id, replay slot or timestamp taken from
/// the copy's sequences, which stay what a copy that carried no firing would have (CR 603.3, 603.3a,
/// 603.10a, 113.7a). An operand the copy has no object for ends the attempt: no ghost and no live
/// fallback.
/// </remarks>
internal struct TriggerBinder(
    IReadOnlyDictionary<Guid, ICard> cards,
    IReadOnlyDictionary<Player, Player> players,
    SimRebinder rebinder)
{
    // Only a repeated reference in the waiting list needs a cursor. The usual case, including
    // an empty copy, allocates no binder or index.
    private Dictionary<TriggeredAbility, Queue<TriggerOccurrence>>? _remaining;

    internal Player? Seat(Player? original) => original is not null && players.TryGetValue(original, out var seat) ? seat : null;

    /// <summary>CR 400.7, 707.10: an operand can still name a card held in no zone. The copy's own
    /// object for it, when it belongs to one of the selected seats.</summary>
    /// <param name="life">Which object the operand is, when its holder says (CR 400.7).</param>
    internal ICard? CopyCard(ICard card, ObjectRef? life = null)
    {
        if (rebinder.HidesCards && card is Card operand && (operand.Owner is null || players.ContainsKey(operand.Owner)))
            return life is { } one ? rebinder.CopyOf(operand, one) : rebinder.CopyOf(operand);
        if (cards.TryGetValue(card.InstanceId, out var mapped)) return mapped;
        return card is Card concrete
            && (concrete.Owner is null || players.ContainsKey(concrete.Owner))
            && (concrete.Controller is null || players.ContainsKey(concrete.Controller))
            ? rebinder.CopyOfACardInNoZone(concrete) : null;
    }

    /// <summary>
    /// Whether a firing whose behaviour is copied as it is (<see cref="TriggerCarry.Rebind"/>) has its
    /// controller among the copy's seats and its source among the copy's cards. Copying it otherwise
    /// would leave it holding the live game's player or card (CR 113.7a): it is reported instead.
    /// </summary>
    internal bool CanRebind(TriggeredAbility firing) =>
        players.ContainsKey(firing.Controller)
        && players.ContainsKey(firing.BuiltFor)
        && (firing.Source is not Card source || CopyCard(source, firing.SourceObject) is not null)
        // The legacy rebinder leaves an unseated player as the original. Validate the
        // event's operands too (e.g. the attacking player who would take the initiative).
        // Storm keeps its existing spell binding until the stack operand migration.
        && TryMap(firing.Firing with { CastSpell = null }, out _)
        && (firing.Firing.CastSpell is not { } cast || players.ContainsKey(cast.Controller))
        && CanRebindTargets(firing);

    private bool CanRebindTargets(TriggeredAbility firing)
    {
        var slots = firing.HeldTargetsForChange.Slots;
        for (var i = 0; i < slots.Count; i++)
            foreach (var target in slots[i])
                if (target.Chosen is Player player && !players.ContainsKey(player)
                    || target.Chosen is ICard card && CopyCard(card, target.Object) is null)
                    return false;
        return true;
    }

    /// <summary>
    /// The copy's object for the firing <paramref name="original"/>, as <paramref name="entryId"/> of
    /// the stack it was on, or waiting when that is null; null when its program, source, seats or
    /// operands are not all the copy's.
    /// </summary>
    internal TriggeredAbility? Bind(TriggeredAbility original, Guid? entryId)
    {
        if (original.Program is not { CanBuild: true } program || !original.CarriesOnlyItsProgram) return null;
        if (original.Source is not Permanent source) return null;
        if (CopyCard(source, original.SourceObject) is not Permanent bearer)
        {
            rebinder.RequireCompatibleSource(source);
            return null;
        }
        if (Seat(original.BuiltFor) is not { } builtFor) return null;

        var occurrence = original.ExportOccurrence(entryId, ref _remaining);
        Player? controller = null;
        if (occurrence.Controller is not null && (controller = Seat(occurrence.Controller)) is null) return null;
        if (!TryMap(occurrence.Firing, out var firing)) return null;

        // CR 603.3d, 115.1: only a stacked firing has chosen targets. A registration reused after
        // a counter can still hold the earlier firing's choices while the next firing waits.
        HeldTargets? targets = null;
        if (entryId is not null && original.HeldTargetsForChange.Slots.Count > 0
            && !TryMapTargets(original.HeldTargetsForChange, out targets))
            return null;

        var shell = program.Build(bearer, builtFor, new TriggerIdentity(occurrence.Id, occurrence.Timestamp, occurrence.ReplaySlot));

        // A firing the registration of its ability made, or the registered object itself: either way
        // the copy's registration is the one the copy carried. A source that has left has none.
        var registered = rebinder.HeldRegistration(original.RegisteredOriginal);
        shell.ImportOccurrence(occurrence, controller, firing, registered, targets);
        return shell;
    }

    /// <summary>
    /// The targets of a firing as the copy holds them: one list for each requirement, in order, an
    /// empty one kept (CR 601.2c, 603.3d), each the copy's seat or card and the object it was when it
    /// was chosen (CR 400.7). False for a target the copy has no object for, or one on the stack,
    /// which the entry index of a later pull request binds: no ghost, no live fallback.
    /// </summary>
    private bool TryMapTargets(HeldTargets held, out HeldTargets? mapped)
    {
        mapped = null;
        var slots = held.Slots;
        var copied = new IReadOnlyList<HeldTarget>[slots.Count];
        for (var i = 0; i < slots.Count; i++)
        {
            var list = new HeldTarget[slots[i].Count];
            for (var j = 0; j < list.Length; j++)
            {
                var target = slots[i][j];
                object? mine = target.Chosen switch
                {
                    Player player => Seat(player),
                    ICard card => CopyCard(card, target.Object),
                    _ => null,
                };
                if (mine is null) return false;
                list[j] = target.Mapped(mine);
            }
            copied[i] = list;
        }
        mapped = new HeldTargets(copied);
        return true;
    }

    private bool TryMap(TriggerFiring firing, out TriggerFiring mapped)
    {
        mapped = default;
        // Both are objects of the live stack, bound by the route that holds the stack's entries.
        if (firing.TargetingEntry is not null || firing.CastSpell is not null) return false;

        var player = Seat(firing.Player);
        var previousMonarch = Seat(firing.PreviousMonarch);
        if ((firing.Player is not null && player is null) || (firing.PreviousMonarch is not null && previousMonarch is null))
            return false;

        TriggeringObject? named = null;
        if (firing.Object is { } object1 && (named = Named(object1)) is null) return false;

        IReadOnlyList<TriggeringObject>? together = null;
        if (firing.Objects is { } objects)
        {
            var list = new List<TriggeringObject>(objects.Count);
            foreach (var item in objects)
            {
                if (Named(item) is not { } mine) return false;
                list.Add(mine);
            }
            together = list;
        }

        TriggeringAttack? attack = null;
        if (firing.Attack is { } declared)
        {
            var defending = Seat(declared.DefendingPlayer);
            if (declared.DefendingPlayer is not null && defending is null) return false;
            object? attacked = declared.Attacked switch
            {
                Player seat => Seat(seat),
                ICard card => CopyCard(card, declared.AttackedObject),
                _ => null,
            };
            if (attacked is null) return false;
            attack = new TriggeringAttack(defending, attacked, declared.AttackedObject);
        }

        mapped = firing with
        {
            Player = player, PreviousMonarch = previousMonarch, Object = named, Objects = together, Attack = attack,
        };
        return true;
    }

    private TriggeringObject? Named(TriggeringObject original) =>
        CopyCard(original.Card, original.Object) is Card card ? new TriggeringObject(card, original.Object) : null;
}
