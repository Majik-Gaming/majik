using Majik.Core.Abilities;
using Majik.Core.Cards;
using DamageAllocation = Majik.Core.Game.DamageAllocation;
using DamageDivisionSpec = Majik.Core.Game.DamageDivisionSpec;
using Majik.Core.Players;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Spell = Majik.Core.Spells.Spell;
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
    SimRebinder rebinder,
    Game.GameServices services)
{
    // Only a repeated reference in the waiting list needs a cursor. The usual case, including
    // an empty copy, allocates no binder or index.
    private Dictionary<TriggeredAbility, Queue<TriggerOccurrence>>? _remaining;
    private Dictionary<ObjectState, ObjectState>? _detachedModeLedgers;

    internal Player? Seat(Player? original) => original is not null && players.TryGetValue(original, out var seat) ? seat : null;

    /// <summary>CR 400.7, 707.10: an operand can still name a card held in no zone. The copy's own
    /// object for it, when it belongs to one of the selected seats.</summary>
    internal ICard? CopyCard(ICard card) => cards.TryGetValue(card.InstanceId, out var mapped) ? mapped
        : card is Card concrete
            && (concrete.Owner is null || players.ContainsKey(concrete.Owner))
            && (concrete.Controller is null || players.ContainsKey(concrete.Controller))
            ? rebinder.CopyOfACardInNoZone(concrete) : null;

    /// <summary>
    /// Whether a firing whose behaviour is copied as it is (<see cref="TriggerCarry.Rebind"/>) has its
    /// controller among the copy's seats and its source among the copy's cards. Copying it otherwise
    /// would leave it holding the live game's player or card (CR 113.7a): it is reported instead.
    /// </summary>
    internal bool CanRebind(TriggeredAbility firing) =>
        players.ContainsKey(firing.Controller)
        && players.ContainsKey(firing.BuiltFor)
        && (firing.Source is not Card source || CopyCard(source) is not null)
        // The legacy rebinder leaves an unseated player as the original. Validate the
        // event's operands too (e.g. the attacking player who would take the initiative).
        && TryMap(firing.Firing, out _)
        && !firing.NamesStackObject
        && CanRebindTargets(firing);

    internal TriggeredAbility? Rebind(TriggeredAbility firing) =>
        CanRebind(firing) ? (TriggeredAbility)rebinder.Rebind(firing)! : null;

    internal DelayedTriggeredAbility? BindDelayedRegistration(DelayedTriggeredAbility original)
    {
        if (original.Program is not TriggerProgram.DelayedProgram program || !original.CarriesOnlyItsProgram
            || Seat(original.BuiltFor) is not { } builtFor || MapDelayedOperands(original) is not { } operands)
            return null;
        var copy = program.Build(operands, builtFor, new TriggerIdentity(original.Id, original.Timestamp, original.ReplayTriggerSlot));
        if (program is TriggerProgram.TurnScopedProgram) rebinder.RememberRegistration(original, copy);
        return copy;
    }

    private DelayedObjectOperands? MapDelayedOperands(DelayedTriggeredAbility original)
    {
        if (original.Source is not ICard bearer || CopyCard(bearer) is not { } source) return null;
        var named = original.About.Named;
        var copied = new TrackedObject[named.Count];
        for (var i = 0; i < named.Count; i++)
        {
            var item = named[i];
            if (CopyCard(item.Card) is not Card card) return null;
            copied[i] = item.CopyFor(card);
        }
        return new(source, original.About.CopyWith(copied), original.CreationSource, original.ExpiresAtCleanup);
    }

    private bool CanRebindTargets(TriggeredAbility firing)
    {
        var slots = firing.HeldTargetsForChange.Slots;
        for (var i = 0; i < slots.Count; i++)
            foreach (var target in slots[i])
                if (target.Chosen is Player player && !players.ContainsKey(player)
                    || target.Chosen is ICard card && CopyCard(card) is null)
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
        object? bearer = original.Source switch
        {
            ICard when program is TriggerProgram.DelayedProgram => MapDelayedOperands((DelayedTriggeredAbility)original),
            // A typed frame builds on an ICard, including an instant's graveyard ability (CR 113.6m).
            ICard card when program is TriggerProgram.FrameProgram => CopyCard(card),
            // Cast keywords can also have a nonpermanent bearer (CR 702.40a, 702.85a, 702.144a).
            ICard spell when program is TriggerProgram.KeywordProgram { Keyword: Keywords.StormHelper.Keyword or Keywords.Demonstrate.Keyword or Keywords.CascadeHelper.Keyword } => CopyCard(spell),
            Permanent permanent => CopyCard(permanent) as Permanent,
            Dungeons.Dungeon dungeon when program is TriggerProgram.RuleProgram { Kind: RuleTrigger.DungeonRoom }
                && Seat(dungeon.Owner) is not null => rebinder.Rebind(dungeon),
            string source when program is TriggerProgram.RuleProgram => source,
            Player source when program is TriggerProgram.RuleProgram => Seat(source),
            _ => null,
        };
        if (bearer is null) return null;
        if (Seat(original.BuiltFor) is not { } builtFor) return null;

        var occurrence = original.ExportOccurrence(entryId, ref _remaining);
        TriggeredAbility.AnnouncedMode? mode = null;
        if (entryId is { } entry && original.HasTypedMode && (mode = original.ModeOfEntry(entry)) is null) return null;
        Player? controller = null;
        if (occurrence.Controller is not null && (controller = Seat(occurrence.Controller)) is null) return null;
        if (!TryMap(occurrence.Firing, out var firing)) return null;

        // CR 603.3d, 115.1: only a stacked firing has chosen targets. A registration reused after
        // a counter can still hold the earlier firing's choices while the next firing waits.
        HeldTargets? targets = null;
        if (entryId is not null && original.HeldTargetsForChange.Slots.Count > 0
            && !TryMapTargets(original.HeldTargetsForChange, out targets))
            return null;

        IReadOnlyList<DamageAllocation>? division = null;
        if (entryId is not null && original.ChosenDamageDivision is { } announced
            && !TryMapDivision(original.DamageDivision, announced, targets, out division)) return null;

        var shell = program.Build(bearer, builtFor, new TriggerIdentity(occurrence.Id, occurrence.Timestamp, occurrence.ReplaySlot));

        // A firing the registration of its ability made, or the registered object itself: either way
        // the copy's registration is the one the copy carried. A source that has left has none.
        var registered = rebinder.Held(original.RegisteredOriginal) as TriggeredAbility;
        shell.ImportOccurrence(occurrence, controller, firing, registered, targets, mode);
        if (entryId is not null) shell.AnnouncedTargetCeilings = original.AnnouncedTargetCeilings;
        if (entryId is null && original.ModeTurnLedger is { } ledger && bearer is Card copy)
            shell.HoldModeTurnLedger(original.Source is Card source && occurrence.SourceObject == source.Ref
                ? copy.TurnLedger : CopyDetachedModeLedger(ledger));
        if (division is not null) shell.SetChosenDamageDivision(division);
        if (program is TriggerProgram.RuleProgram { Kind: RuleTrigger.IncreaseSpeed })
            Keywords.SpeedRules.CopyUndo(original, shell);
        return shell;
    }

    // CR 400.7: all waiting firings of an old source incarnation share one ledger inside this fork.
    private ObjectState CopyDetachedModeLedger(ObjectState original)
    {
        var ledgers = _detachedModeLedgers ??= new(ReferenceEqualityComparer.Instance);
        if (!ledgers.TryGetValue(original, out var copy))
            ledgers.Add(original, copy = original.CopyTurnLedger());
        return copy;
    }

    // CR 601.2d, 603.3d: remap the chosen object at each announced position.
    // The share stays in that position even if that object has since left its zone.
    private static bool TryMapDivision(DamageDivisionSpec? spec, IReadOnlyList<DamageAllocation> announced,
        HeldTargets? targets, out IReadOnlyList<DamageAllocation>? mapped)
    {
        mapped = null;
        if (spec is not { TargetSlotIndex: >= 0 } division || targets is null
            || division.TargetSlotIndex >= targets.Slots.Count) return false;
        var slot = targets.Slots[division.TargetSlotIndex];
        if (slot.Count != announced.Count) return false;
        var shares = new DamageAllocation[announced.Count];
        for (var i = 0; i < shares.Length; i++)
        {
            var share = announced[i];
            if ((uint)share.TargetSlotPosition >= (uint)slot.Count) return false;
            shares[i] = share with { Target = slot[share.TargetSlotPosition].Chosen };
        }
        mapped = shares;
        return true;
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
                    ICard card => CopyCard(card),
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
                ICard card => CopyCard(card),
                _ => null,
            };
            if (attacked is null) return false;
            attack = declared with { DefendingPlayer = defending, Attacked = attacked };
        }

        // Cast mana value, paid mana and card types are values in the firing. No stack object is needed to restore them.
        mapped = firing with
        {
            Player = player, PreviousMonarch = previousMonarch, Object = named, Objects = together, Attack = attack,
            TargetingEntry = null, CastSpell = null,
        };
        return true;
    }

    // CR 603.3, 608.2h: the operands are restored only after every selected stack entry has a shell.
    internal bool BindStackOperands(TriggeredAbility original, TriggeredAbility copy, ForkEntryIndex? entries)
    {
        if (!original.NamesStackObject) return true;
        if (original.ReadsCastSpellPower) return BindCastPower(original.Firing, copy, entries);
        var firing = original.Firing;

        IStackObject? targeting = null;
        if (firing.TargetingEntry is { } target)
        {
            if (original.Program is not TriggerProgram.WardProgram) return false;
            var present = false;
            targeting = entries?.Find(target, out present);
            if (targeting is null && present) return false;
        }

        ISpell? cast = null;
        if (firing.CastSpell is { } spell)
        {
            if (original.Program is not (TriggerProgram.KeywordProgram { Keyword: Keywords.StormHelper.Keyword or Keywords.Demonstrate.Keyword }
                or { CopiesTriggeringCast: true })) return false;
            var present = false;
            cast = entries?.Find(spell, out present) as Spell;
            if (cast is Spell { Program: null }) return false;
            if (cast is null && !present && spell is Spell departed) cast = CopyDepartedSpell(departed, entries);
            if (cast is null) return false;
        }

        copy.RestoreFiring(copy.Firing with { TargetingEntry = targeting, CastSpell = cast });
        return true;
    }

    private bool BindCastPower(TriggerFiring original, TriggeredAbility copy, ForkEntryIndex? entries)
    {
        if (original.Object is not { } named || copy.Firing.Object is not { } mapped) return false;
        if (!named.HasStayedIn(Zones.ZoneType.Stack))
            return mapped.Card.Memory?.Of(mapped.Object) is { Zone: Zones.ZoneType.Stack };

        // CR 400.7, 608.2h. While the card still reads as a spell, it needs the
        // original cast occurrence. Another spell with the same card and caster
        // cannot supply it, including during a move that has already popped the entry.
        if (original.CastSpell is not Spell { IsCopy: false } cast
            || entries?.Find(cast, out _) is not Spell { IsCopy: false } restored
            || restored.SourceObject != mapped.Object || !ReferenceEquals(restored.Card, mapped.Card)
            || !ReferenceEquals(restored.Controller, Seat(cast.Controller)) || !mapped.HasStayedIn(Zones.ZoneType.Stack))
            return false;

        copy.RestoreFiring(copy.Firing with { CastSpell = restored });
        return true;
    }

    private Spell? CopyDepartedSpell(Spell spell, ForkEntryIndex? entries)
    {
        if (entries?.TryGetDeparted(spell, out var cached) == true) return cached;
        Spell? copy = null;
        if (spell.Program is { } program && spell.PermanentCopy?.CreateAbilities is null
            && CopyCard(spell.Card) is { } card && Seat(spell.Controller) is { } controller)
        {
            var shell = Stack.Stack.RestoreSpell(spell, card, controller, players, rebinder);
            if ((spell.GiftRecipient is null || shell.GiftRecipient is not null)
                && CopySpellTargets(spell, shell, entries) && program.Restore(shell, services))
                copy = shell;
        }
        entries?.RememberDeparted(spell, copy);
        return copy;
    }

    internal bool CopySpellTargets(Spell spell, Spell copy, ForkEntryIndex? entries)
    {
        var binder = this;
        var complete = true;
        spell.CopyTargetsInto(copy, (raw, _) => Remap(raw), target => new Target(target.Id, target.TargetType,
            target is Target { TargetObject: { } raw } ? Remap(raw) : Missing(null)));
        return complete;

        object Missing(Guid? stackId)
        {
            complete = false;
            return new UnmappedStackOperand(stackId);
        }

        object Remap(object raw) => raw switch
        {
            IStackObject onStack => RemapStackTarget(onStack),
            Player player => binder.Seat(player) is { } mapped ? mapped : Missing(null),
            ICard card => binder.CopyCard(card) is { } mapped ? mapped : Missing(null),
            UnmappedStackOperand { Departed: true } departed => departed,
            UnmappedStackOperand missing => Missing(missing.StackObject),
            _ => Missing(null),
        };

        object RemapStackTarget(IStackObject target)
        {
            var present = false;
            if (entries?.Find(target, out present) is { } mapped) return mapped;
            // CR 115.7, 608.2b, 707.10c: an expired target can still be kept or replaced.
            // An entry that was present and could not be mapped still makes the fork incomplete.
            return !present && spell.Controller.Game?.Services.Stack.Contains(target) == false
                ? new UnmappedStackOperand(target.Id, Departed: true)
                : Missing(target.Id);
        }
    }

    private TriggeringObject? Named(TriggeringObject original) =>
        CopyCard(original.Card) is Card card ? new TriggeringObject(card, original.Object) : null;
}
