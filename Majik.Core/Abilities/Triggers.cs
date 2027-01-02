using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>
/// Static factory of common <see cref="ITriggerCondition"/> instances.
/// Composes <see cref="EventTriggerCondition{TEvent}"/> with predicates that
/// encode common Magic trigger phrases ("when X enters", "when X dies", ...).
/// </summary>
public static class Triggers
{
    /// <summary>Whether the hit reached the named recipient (CR 102.2, 102.3, 109.5).</summary>
    internal static bool IsDamagedSeat(Definitions.TriggerPlayer to, Players.Player you, Players.Player damaged) => to switch
    {
        Definitions.TriggerPlayer.You => you.Id == damaged.Id,
        Definitions.TriggerPlayer.AnOpponent => you.Id != damaged.Id && you.Game?.AreOpponents(you.Id, damaged.Id) != false,
        _ => true,
    };

    // ── Attack and block conditions ─────────────────────────────────────
    // Each stamps the firing with the creature it names (CR 113.7a, 400.7), and
    // is "self" relative to the ability's source, so it holds for a granted or
    // copied ability too. An optional filter on the other creature is read as
    // the pair is made (CR 509.3f).

    /// <summary>CR 508.3a, 509.3a — "whenever this creature attacks or blocks": once for its attack,
    /// or once for the declaration it blocks in, however many creatures it blocks. One put onto the
    /// battlefield attacking or blocking did neither. The firing names the creature itself.</summary>
    internal static ITriggerCondition AttacksOrBlocksSelf(bool onlyBlocks = false,
        Func<TriggeredAbility, bool>? qualification = null)
    {
        var declaration = onlyBlocks ? AttacksOrBlocks.Blocks : AttacksOrBlocks.Instance;
        return qualification is null ? declaration : new QualifiedDeclaration(declaration, qualification);
    }

    /// <summary>CR 509.3b — "whenever this creature blocks a creature": once for each attacker it is
    /// declared blocking, that attacker the firing's object. Not for one put onto the battlefield
    /// blocking.</summary>
    internal static ITriggerCondition BlocksACreatureSelf(Func<Permanent, bool>? attacker = null) =>
        new EventTriggerCondition<AttackerBlockedByCreature>((pair, ability) =>
            !pair.PutBlocking && IsSource(ability, pair.Blocker, pair.BlockerObject)
            && Names(ability, pair.Attacker, pair.AttackerObject, attacker));

    /// <summary>CR 509.3c — "whenever this creature becomes blocked": once as it becomes a blocked
    /// creature, however many block it. The firing names the creature itself.</summary>
    internal static ITriggerCondition BecomesBlockedSelf() => BecomesBlocked.Instance;

    /// <summary>CR 509.3b, 509.3d — "whenever this creature blocks or becomes blocked by a
    /// [creature]": once for each creature on the other side of a new pair, that creature the
    /// firing's object. A source put onto the battlefield blocking did not block (509.3b); a
    /// creature put blocking the source does block it (509.3d).</summary>
    internal static ITriggerCondition BlocksOrBecomesBlockedByACreatureSelf(Func<Permanent, bool>? other = null) =>
        new EventTriggerCondition<AttackerBlockedByCreature>((pair, ability) =>
            IsSource(ability, pair.Attacker, pair.AttackerObject)
                ? Names(ability, pair.Blocker, pair.BlockerObject, other)
                : !pair.PutBlocking && IsSource(ability, pair.Blocker, pair.BlockerObject)
                    && Names(ability, pair.Attacker, pair.AttackerObject, other));

    private static bool IsSource(ITriggeredAbility ability, Permanent creature, ObjectRef atBlock) =>
        ReferenceEquals(ability.Source, creature) && creature.Ref == atBlock;

    private static bool Names(ITriggeredAbility ability, Permanent creature, ObjectRef named,
        Func<Permanent, bool>? filter)
    {
        if (ability is not TriggeredAbility firing || filter?.Invoke(creature) == false) return false;
        firing.SetTriggeringObject(creature, named);
        return true;
    }

    // A condition over a marker two events share, which EventTriggerCondition<T> cannot name.
    private sealed class AttacksOrBlocks(bool onlyBlocks) : ITriggerCondition
    {
        internal static readonly AttacksOrBlocks Instance = new(false);
        internal static readonly AttacksOrBlocks Blocks = new(true);

        private readonly bool _onlyBlocks = onlyBlocks;

        public Type EventType => typeof(IAttackOrBlockDeclaration);

        public bool Matches(GameEvent e, ITriggeredAbility ability) =>
            ability is TriggeredAbility { Source: Permanent bearer } firing && e switch
            {
                CreatureAttacksEvent attack => !_onlyBlocks && ReferenceEquals(attack.Attacker, bearer),
                BlockersDeclaredEvent declared => declared.Combat.DeclaredAsBlocker(bearer.Ref),
                _ => false,
            } && Names(firing, bearer, bearer.Ref, filter: null);
    }

    // CR 603.2: "while ..." is part of the event, asked only as the declaration is made.
    private sealed class QualifiedDeclaration(ITriggerCondition declaration, Func<TriggeredAbility, bool> qualification)
        : ITriggerCondition
    {
        public Type EventType => declaration.EventType;

        public bool Matches(GameEvent e, ITriggeredAbility ability) =>
            declaration.Matches(e, ability) && ability is TriggeredAbility firing && qualification(firing);
    }

    private sealed class BecomesBlocked : ITriggerCondition
    {
        internal static readonly BecomesBlocked Instance = new();

        public Type EventType => typeof(ICombatBlockEvent);

        public bool Matches(GameEvent e, ITriggeredAbility ability) =>
            ability is TriggeredAbility { Source: Permanent bearer } firing && e switch
            {
                BlockersDeclaredEvent declared => declared.Combat.BecameBlockedInDeclaration(bearer.Ref),
                AttackerBecameBlockedEvent blocked => bearer.Ref == blocked.Attacker,
                _ => false,
            } && Names(firing, bearer, bearer.Ref, filter: null);
    }

    /// <summary>CR 509.3d — fire for each creature that becomes a blocker of a matching attacker.</summary>
    internal static ITriggerCondition BecomesBlockedByACreature(Func<Permanent, bool> attacker) =>
        new EventTriggerCondition<AttackerBlockedByCreature>((pair, ability) =>
        {
            if (ability is not TriggeredAbility firing
                || pair.Attacker.Ref != pair.AttackerObject || !attacker(pair.Attacker))
                return false;

            firing.SetTriggeringObject(pair.Blocker, pair.BlockerObject);
            return true;
        });

    /// <summary>CR 120.8, 603.2: positive damage to this source, including combat damage.</summary>
    internal static ITriggerCondition DamageReceived(bool captureDamagingController = false) =>
        new EventTriggerCondition<DamageDealtEvent>((e, ability) =>
        {
            if (ability is not TriggeredAbility firing || e.Amount <= 0 || !ReferenceEquals(e.TargetCard, firing.Source))
                return false;

            if (captureDamagingController)
            {
                // CR 109.5: use the damaging source's controller when damage is dealt.
                if (e.DealingController is not { } controller) return false;
                firing.SetTriggeringPlayer(controller);
            }

            firing.SetTriggeringAmount(e.Amount);
            return true;
        });

    /// <summary>CR 603.2, 603.6a. Evaluate this predicate after all objects have moved.</summary>
    public static ITriggerCondition AfterZoneChange(Func<CardMovedEvent, ITriggeredAbility, bool> matches) =>
        new EventTriggerCondition<CardMovedEvent>(matches, ZoneTriggerTiming.Ordinary);

    private static ITriggerCondition BeforeZoneChange(Func<CardMovedEvent, bool> eligible,
        Func<CardMovedEvent, ITriggeredAbility, bool> matches) =>
        new EventTriggerCondition<CardMovedEvent>((e, a) => eligible(e) && matches(e, a),
            ZoneTriggerTiming.LookBack, e => eligible(e) ? ZoneTriggerTiming.LookBack : ZoneTriggerTiming.Inapplicable);

    /// <summary>CR 603.10a. The source and the departing permanent are read before the move.</summary>
    public static ITriggerCondition OnLeavesBattlefield(Func<CardMovedEvent, ITriggeredAbility, bool> matches) =>
        BeforeZoneChange(e => e.LeavesBattlefield, matches);

    /// <summary>CR 603.10a. Includes cards leaving a graveyard for the battlefield.</summary>
    public static ITriggerCondition OnLeavesGraveyard(Func<CardMovedEvent, ITriggeredAbility, bool> matches) =>
        BeforeZoneChange(e => e.FromZone == ZoneType.Graveyard && e.ToZone != ZoneType.Graveyard, matches);

    internal static ITriggerCondition OnLeavesBattlefieldOrGraveyard(Func<CardMovedEvent, ITriggeredAbility, bool> matches) =>
        BeforeZoneChange(e => e.LeavesBattlefield || e.FromZone == ZoneType.Graveyard && e.ToZone != ZoneType.Graveyard, matches);

    /// <summary>CR 603.10a, 400.2. Face-down objects on the battlefield or stack are still visible.</summary>
    public static ITriggerCondition OnVisibleObjectPutIntoHandOrLibrary(Func<CardMovedEvent, ITriggeredAbility, bool> matches) =>
        BeforeZoneChange(e => e.ToZone is ZoneType.Hand or ZoneType.Library
            && e.FromZone != e.ToZone && e.VisibleBefore.Everyone, matches);

    /// <summary>CR 603.6c. The predicate reads <see cref="CardMovedEvent.ArrivedCard"/> in the graveyard.</summary>
    public static ITriggerCondition OnPutIntoGraveyardFromAnywhere(Func<CardMovedEvent, ITriggeredAbility, bool> matches) =>
        new EventTriggerCondition<CardMovedEvent>((e, a) => e.ToZone == ZoneType.Graveyard && matches(e, a), ZoneTriggerTiming.Arrival);

    internal static ITriggerCondition OnEntersOrLeavesBattlefield(Func<CardMovedEvent, ITriggeredAbility, bool> matches) =>
        new EventTriggerCondition<CardMovedEvent>((e, a) => (e.LeavesBattlefield || e.ToZone == ZoneType.Battlefield)
            && matches(e, a), ZoneTriggerTiming.LookBack,
            e => e.LeavesBattlefield ? ZoneTriggerTiming.LookBack : ZoneTriggerTiming.Ordinary);

    /// <summary>CR 701.21a, 603.10a. A sacrifice looks back even when the destination was replaced.</summary>
    public static ITriggerCondition OnSacrifice(Func<PermanentSacrificedEvent, ITriggeredAbility, bool> matches) =>
        new EventTriggerCondition<PermanentSacrificedEvent>(matches, ZoneTriggerTiming.LookBack);

    /// <summary>
    /// A condition that never matches a live game event. Used for abilities
    /// that are placed directly onto the pending queue (CR 603.3 — already
    /// "triggered") rather than evaluated against an event. The ability still resolves off the
    /// stack normally; this condition just guarantees it is never re-fired by
    /// <see cref="TriggerManager.EvaluateTriggers"/>.
    /// </summary>
    public static ITriggerCondition Never()
        => new EventTriggerCondition<GameEvent>((_, _) => false);

    /// <summary>CR 701.27f / 701.28a. A transform or convert into the specified characteristics.</summary>
    public static ITriggerCondition OnThisTransformsInto(Func<Permanent, bool> matches) =>
        new EventTriggerCondition<PermanentFaceChanged>((e, ability) =>
            ReferenceEquals(e.Permanent, ability.Source) && matches(e.Permanent));

    /// <summary>
    /// "When ~ enters the battlefield" — fires when the given source card moves
    /// to the battlefield.
    /// </summary>
    public static ITriggerCondition OnEnterBattlefieldSelf(ICard source, bool untapped = false)
    {
        if (source == null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        return new EventTriggerCondition<CardMovedEvent>(
            (e, _) => ReferenceEquals(e.ArrivedCard, source) && e.ToZone == ZoneType.Battlefield
                && (!untapped || e.EnteredTapped is false), ZoneTriggerTiming.Ordinary)
        {
            FiresOnlyOnOwnEntry = true,
        };
    }

    /// <summary>
    /// "Whenever a creature enters the battlefield" — fires for any creature entering.
    /// </summary>
    public static ITriggerCondition OnAnyCreatureEntersBattlefield()
    {
        return Triggers.AfterZoneChange(
            (e, _) => e.ToZone == ZoneType.Battlefield && CurrentCharacteristics.HasType(e.Card, CardType.Creature));
    }

    /// <summary>
    /// #3929 — "if it entered from your graveyard or you cast it from your
    /// graveyard" (Prized Amalgam, Archfiend's Vessel, Breathless Knight): the
    /// permanent in <paramref name="e"/> entered the battlefield straight out
    /// of <paramref name="you"/>'s graveyard (undying, persist, reanimation:
    /// every such move is announced, see <see cref="Zones.Zone"/>), or
    /// resolved from a spell <paramref name="you"/> cast from your graveyard
    /// (CR 601.2; flashback, escape, unearth-style permissions).
    /// </summary>
    public static bool EnteredFromYourGraveyardOrCastFromIt(CardMovedEvent e, Player you)
    {
        if (e.ToZone != ZoneType.Battlefield) return false;
        if (e.FromZone == ZoneType.Graveyard) return ReferenceEquals(e.Card.Owner, you);
        return e.FromZone == ZoneType.Stack
            && e.Card is Card { WasCastFromGraveyard: true }
            && ReferenceEquals(e.Card.Owner, you)
            && ReferenceEquals(e.Card.Controller, you);
    }

    /// <summary>
    /// "Whenever another creature you control enters" — fires on a creature
    /// other than <paramref name="self"/> entering the battlefield under
    /// <paramref name="controller"/>. Models the Soul Warden / Guide of
    /// Souls / Soul Attendant family.
    /// </summary>
    public static ITriggerCondition OnAnotherCreatureYouControlEnters(
        Player controller, ICard self)
    {
        // CR 603.3a: "you" is the ability's controller as it triggers, which is a stolen source's new controller.
        return Triggers.AfterZoneChange(
            (e, ability) => e.ToZone == ZoneType.Battlefield
                   && CurrentCharacteristics.HasType(e.Card, CardType.Creature)
                   && !ReferenceEquals(e.Card, self)
                   && ReferenceEquals(e.Card.Controller, You(ability, controller)));
    }

    /// <summary>
    /// "When ~ dies" — creature moving from battlefield to graveyard (Rule 700.4).
    /// </summary>
    public static ITriggerCondition OnDies(ICard source)
    {
        if (source == null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        return ThisLeavesTheBattlefield.Dies.Watching(source);
    }

    /// <summary>
    /// CR 701.43, 603.2 — "Whenever you exert a creature": the one exert
    /// (<see cref="Majik.Core.Keywords.ExertAction"/>) announced a creature
    /// exerted by <paramref name="source"/>'s controller, this one or another.
    /// An exerted land (Arena of Glory) is not a creature.
    /// </summary>
    public static ITriggerCondition OnYouExertACreature(Permanent source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new EventTriggerCondition<Majik.Core.Events.KeywordActionEvent>((e, _) =>
            e.Action == Majik.Core.Keywords.KeywordActionFamilies.Exert
            && ReferenceEquals(e.Player, source.Controller)
            && e.Objects.OfType<Permanent>().Any(p => CurrentCharacteristics.HasType(p, CardType.Creature)));
    }

    /// <summary>
    /// CR 603.7c / 603.10a — "when that creature dies", for a delayed triggered
    /// ability: one of the objects <paramref name="about"/> names is put into a
    /// graveyard from the battlefield. The same card back on the battlefield is
    /// another creature (CR 400.7), and its death is not this event.
    /// </summary>
    public static ITriggerCondition OnDies(About about)
    {
        ArgumentNullException.ThrowIfNull(about);
        return OnLeavesBattlefield((e, _) => IsWatchedDeath(e, about));
    }

    internal static ITriggerCondition OnWatchedDeath(About about) =>
        OnLeavesBattlefield((e, ability) =>
        {
            if (!IsWatchedDeath(e, about)) return false;
            // CR 603.10a, 608.2h. Every firing carries the object's own departure for its instruction.
            if (ability is TriggeredAbility firing && e.DepartedCard is Card card && e.ObjectThatLeft is { } departed)
                firing.SetTriggeringObject(card, departed);
            return true;
        });

    private static bool IsWatchedDeath(CardMovedEvent move, About about) =>
        move.ToZone == ZoneType.Graveyard && about.IsAbout(move);

    /// <summary>"When this dies, if it was a creature": <see cref="OnDies(ICard)"/>
    /// reading the type it had as it left (CR 603.4, 603.10a).</summary>
    public static ITriggerCondition OnDiesAsACreature(ICard source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return OnLeavesBattlefield(
            (e, _) => ReferenceEquals(e.DepartedCard, source)
                      && e.ToZone == ZoneType.Graveyard
                      && e.LkiHasType(Majik.Core.Cards.Types.CardType.Creature));
    }

    /// <summary>
    /// "Whenever you tap an untapped creature an opponent controls" — fires on
    /// a <see cref="PermanentTappedEvent"/> when (a) the tap was caused by
    /// <paramref name="controller"/> (the "you"), (b) the tapped permanent is
    /// a creature, and (c) it is controlled by an opponent of
    /// <paramref name="controller"/>. Models Solitary Sanctuary
    /// (CR 603.2 — the trigger event is "you tapping", so a tap with no
    /// attributed actor, or a tap of your own / your other opponents'
    /// creatures by someone else, does not fire).
    /// </summary>
    public static ITriggerCondition OnYouTapCreatureAnOpponentControls(Player controller)
    {
        if (controller == null)
        {
            throw new ArgumentNullException(nameof(controller));
        }

        return new EventTriggerCondition<PermanentTappedEvent>((e, ability) =>
            You(ability, controller) is var you && ReferenceEquals(e.CausedBy, you)
            && CurrentCharacteristics.HasType(e.Permanent, CardType.Creature)
            && Targeting.ObjectFilter.MatchesController(Targeting.ObjectFilter.AnOpponentControls, you, e.Permanent.Controller));
    }

    /// <summary>
    /// CR 603.2 — "Whenever ~ becomes tapped, …" self-tap trigger. Fires on a
    /// <see cref="PermanentTappedEvent"/> whose <see cref="PermanentTappedEvent.Permanent"/>
    /// IS <paramref name="source"/> (reference match), regardless of WHO caused
    /// the tap (City of Brass deals 1 damage to its controller whenever it
    /// becomes tapped for ANY reason — its own mana ability, an opponent's "tap
    /// target land", the attack tap, …). Distinct from
    /// <see cref="OnYouTapCreatureAnOpponentControls"/>, which keys on the
    /// <em>tapper</em> ("whenever you tap …"); this keys on the
    /// <em>permanent becoming tapped</em>, so <see cref="PermanentTappedEvent.CausedBy"/>
    /// is not read. <see cref="Permanent.Tap(Player?)"/> only publishes the
    /// event on a real state change (it throws if already tapped), so this never
    /// double-fires for a single tap.
    /// </summary>
    public static ITriggerCondition OnThisBecomesTapped(ICard source)
    {
        if (source == null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        return new EventTriggerCondition<PermanentTappedEvent>(
            (e, _) => ReferenceEquals(e.Permanent, source));
    }

    /// <summary>
    /// "Whenever PLAYER draws a card" — fires when the given player draws.
    /// </summary>
    public static ITriggerCondition OnCardDrawnByPlayer(Player player)
    {
        if (player == null)
        {
            throw new ArgumentNullException(nameof(player));
        }

        return new EventTriggerCondition<CardDrawnEvent>(
            (e, _) => ReferenceEquals(e.Player, player));
    }

    /// <summary>
    /// CR 603.2 — "whenever you cast your Nth spell each turn". The count is the
    /// player's turn history, so it includes spells cast before the source was
    /// there, and the one that is being announced: the turn driver's typed
    /// <see cref="SpellCastEvent"/> handler counts the spell before the trigger
    /// manager reads the event (<see cref="EventBus"/> runs typed handlers first).
    /// "You" is the ability's controller as the spell is cast (CR 109.5).
    /// </summary>
    public static ITriggerCondition OnYouCastYourNthSpellEachTurn(int n) =>
        new EventTriggerCondition<SpellCastEvent>((e, ability) =>
            e.Spell.Controller is { } caster && ReferenceEquals(caster, ability.Controller)
            && caster.SpellsCastThisTurn == n);

    /// <summary>CR 700.14, 603.2 — "Whenever you expend N": spending mana takes
    /// the caster's tally from below <paramref name="n"/> to at least that much.
    /// "You" is the ability's controller at the payment (CR 109.5).</summary>
    internal static ITriggerCondition OnExpend(Player builtFor, int n) =>
        new EventTriggerCondition<SpellManaPayment>((e, ability) =>
            ReferenceEquals(e.Payer, You(ability, builtFor)) && e.Before < n && n <= e.After);

    // CR 601.2i, 707.10: a copy put directly on the stack publishes no cast event.
    internal static ITriggerCondition OnYouCastSpell(Player builtFor, CostSpellFilter? filter, Func<Player, bool>? atOrdinal,
        TriggerDef.SpellCast.AnnouncedTargetTest? targets = null, TriggerDef.SpellCast.ManaValueTest? manaValue = null,
        OptionalPriceKind? paidPrice = null) =>
        new EventTriggerCondition<SpellCastEvent>((e, ability) => ReferenceEquals(e.Spell.Controller, You(ability, builtFor))
            && (paidPrice is null || (paidPrice == OptionalPriceKind.Kicker
                ? e.Spell is Spells.Spell { WasKicked: true }
                : e.Spell is Spells.Spell { Program: { } program } && program.Paid(paidPrice.Value)))
            && MatchesCast(e, ability, filter, atOrdinal, targets, manaValue));

    // CR 601.2i, 707.10: cast, or put on the stack as a copy under your control.
    internal static ITriggerCondition OnYouCastOrCopySpell(Player builtFor, CostSpellFilter filter) =>
        new EventTriggerCondition<SpellCastOrCopiedEvent>((e, ability) =>
            ReferenceEquals(e.Spell.Controller, You(ability, builtFor)) && CastMatches(e.Spell.Card, filter));

    // CR 102.2–4, 601.2i, 603.3a: an opponent of the ability's controller casts a qualifying spell.
    internal static ITriggerCondition OnOpponentCastSpell(Player builtFor, CostSpellFilter? filter, Func<Player, bool>? atOrdinal,
        TriggerDef.SpellCast.AnnouncedTargetTest? targets = null, TriggerDef.SpellCast.ManaValueTest? manaValue = null) =>
        new EventTriggerCondition<SpellCastEvent>((e, ability) =>
        {
            var you = You(ability, builtFor);
            var caster = e.Spell.Controller;
            return you.Id != caster.Id && you.Game?.AreOpponents(you.Id, caster.Id) != false
                && MatchOtherCast(e, ability, filter, atOrdinal, targets, manaValue);
        });

    internal static bool CastMatches(ICard card, CostSpellFilter filter)
    {
        IReadOnlySet<ManaColor>? colors = null;
        return filter.Matches(card, ref colors);
    }

    /// <summary>"Whenever a player casts their Nth spell each turn"; counted as
    /// <see cref="OnYouCastYourNthSpellEachTurn"/> counts.</summary>
    public static ITriggerCondition OnAnyPlayerCastsTheirNthSpellEachTurn(int n) =>
        new EventTriggerCondition<SpellCastEvent>((e, _) => e.Spell.Controller is { } caster && caster.SpellsCastThisTurn == n);

    /// <summary>
    /// "Whenever a player casts a spell" — fires on any spell cast.
    /// </summary>
    public static ITriggerCondition OnSpellCast() => OnSpellCast(null, null);

    internal static ITriggerCondition OnSpellCast(CostSpellFilter? filter, Func<Player, bool>? atOrdinal,
        TriggerDef.SpellCast.AnnouncedTargetTest? targets = null, TriggerDef.SpellCast.ManaValueTest? manaValue = null) =>
        new EventTriggerCondition<SpellCastEvent>((e, ability) =>
            MatchOtherCast(e, ability, filter, atOrdinal, targets, manaValue));

    private static bool MatchesCast(SpellCastEvent cast, ITriggeredAbility ability, CostSpellFilter? filter,
        Func<Player, bool>? atOrdinal, TriggerDef.SpellCast.AnnouncedTargetTest? targets,
        TriggerDef.SpellCast.ManaValueTest? manaValue)
    {
        if (atOrdinal is not null && !atOrdinal(cast.Spell.Controller)
            || filter is not null && !CastMatches(cast.Spell.Card, filter)
            || manaValue is not null && !manaValue.Matches(cast.Spell, ability.Source)) return false;
        if (targets is null or TriggerDef.SpellCast.AnnouncedTargetTest.None) return true;
        if (cast.Spell is not Spells.Spell spell || spell.ChosenTargets.Count == 0) return false;
        if (targets is TriggerDef.SpellCast.AnnouncedTargetTest.Matching matching)
            return matching.Matches(spell, ability.Source as Permanent, You(ability, spell.Controller));

        // CR 115.9a: each announced occurrence counts, even across clauses or chosen modes.
        (ability as TriggeredAbility)?.SetTriggeringAmount(spell.ChosenTargets.Count);
        return true;
    }

    private static bool MatchOtherCast(SpellCastEvent cast, ITriggeredAbility ability, CostSpellFilter? filter,
        Func<Player, bool>? atOrdinal, TriggerDef.SpellCast.AnnouncedTargetTest? targets,
        TriggerDef.SpellCast.ManaValueTest? manaValue)
    {
        if (!MatchesCast(cast, ability, filter, atOrdinal, targets, manaValue)) return false;
        if (ability is TriggeredAbility firing) firing.SetTriggeringPlayer(cast.Spell.Controller);
        return true;
    }

    /// <summary>
    /// CR 601.2i / 603.3 — "When you cast this spell, …" self-cast trigger.
    /// Fires on the <see cref="SpellCastEvent"/> whose spell IS
    /// <paramref name="source"/> (reference match). The source-card match
    /// already implies "you cast" — the card is on the stack as a spell only
    /// under its controller's cast (CR 601.2) — so no controller read is
    /// needed. Self-scoped sibling of <see cref="OnSpellCast"/> /
    /// <see cref="OnNonCreatureSpellCastByController"/> (which match OTHER
    /// spells).
    /// </summary>
    public static ITriggerCondition OnCastSelf(Majik.Core.Cards.ICard source)
    {
        return new EventTriggerCondition<SpellCastEvent>(
            (e, _) => ReferenceEquals(e.Spell.Card, source));
    }

    /// <summary>
    /// CR 702.108a — Prowess. "Whenever you cast a noncreature spell, this
    /// gets +1/+1 until end of turn." Fires on SpellCastEvent where the
    /// spell's controller is <paramref name="controller"/> AND the spell
    /// is non-creature.
    /// </summary>
    public static ITriggerCondition OnNonCreatureSpellCastByController(Player controller)
    {
        // "You" is the controller of the ability now (CR 109.5), not the player it was built for.
        return new EventTriggerCondition<SpellCastEvent>((e, ability) =>
            ReferenceEquals(e.Spell.Controller, You(ability, controller))
            && !CurrentCharacteristics.HasType(e.Spell.Card, Majik.Core.Cards.Types.CardType.Creature));
    }

    /// <summary>
    /// CR 508.1f — "Whenever ~ attacks, …" per-attacker trigger. Fires
    /// on CreatureAttacksEvent matching <paramref name="source"/>.
    /// </summary>
    public static ITriggerCondition OnAttackSelf(Majik.Core.Cards.ICard source)
    {
        return new EventTriggerCondition<Majik.Core.Domain.DomainEvents.CreatureAttacksEvent>(
            (e, _) => ReferenceEquals(e.Attacker, source));
    }

    /// <summary>
    /// CR 510.2, 603.2 — "Whenever ~ deals combat damage to a player, …". Fires on
    /// <see cref="Majik.Core.Domain.DomainEvents.CombatDamageDealtEvent"/> dealt by <paramref name="source"/> to a
    /// player.
    /// </summary>
    public static ITriggerCondition OnCombatDamageToAPlayerSelf(Majik.Core.Cards.ICard source)
    {
        return new EventTriggerCondition<Majik.Core.Domain.DomainEvents.CombatDamageDealtEvent>(
            (e, _) => ReferenceEquals(e.Source, source) && e.TargetPlayer != null);
    }

    /// <summary>
    /// "Whenever a land you control enters, …" (CR 603.6a; "landfall" is an
    /// ability word, CR 207.2c): once for each land that enters (CR 603.2c)
    /// under the control of the ability's "you" as it triggers (CR 109.5,
    /// 603.3a), which is <paramref name="builtFor"/> only while nothing says
    /// otherwise (#5964).
    /// </summary>
    public static ITriggerCondition OnLandEntersUnderControl(Player builtFor)
    {
        return Triggers.AfterZoneChange((e, ability) =>
            e.ToZone == ZoneType.Battlefield
            && CurrentCharacteristics.HasType(e.Card, CardType.Land)
            && ReferenceEquals(e.Card.Controller, You(ability, builtFor)));
    }

    /// <summary>
    /// CR 603.3 / CR 603.6e — "Whenever an artifact you control enters, …"
    /// The modern reminder-free wording "enters" means a permanent entering
    /// the battlefield (CR 603.6e). Fires on CardMovedEvent → Battlefield
    /// where the entering card has the Artifact type and its controller is
    /// <paramref name="controller"/>. Models the Ovalchase Daredevil /
    /// Inventors' Fair-style artifact-enters family.
    /// </summary>
    public static ITriggerCondition OnArtifactYouControlEnters(Player controller)
    {
        return Triggers.AfterZoneChange((e, ability) =>
            e.ToZone == ZoneType.Battlefield
            && CurrentCharacteristics.HasType(e.Card, CardType.Artifact)
            && ReferenceEquals(e.Card.Controller, You(ability, controller)));
    }

    /// <summary>CR 500 — "At the beginning of your upkeep / end step / draw
    /// step, …" trigger. Fires on StepStartedEvent matching the requested
    /// step, on the turns of the player the ability's "you" is (#4225): the
    /// current controller of its source permanent as the step begins (CR 108.4,
    /// 110.2), so a stolen permanent's "your upkeep" happens on the thief's
    /// upkeep. <paramref name="controller"/> is used only when the source is
    /// not a permanent on the battlefield (a card in a graveyard or hand) and
    /// for a delayed trigger, whose "you" is fixed when it is created (CR
    /// 603.7d).</summary>
    public static ITriggerCondition OnStepBegin(
        Player controller, Majik.Core.StateMachine.StepStateType step)
    {
        return new EventTriggerCondition<Majik.Core.Events.StepStartedEvent>((e, ability) =>
            e.StepType == step
            && ReferenceEquals(e.Player, You(ability, controller)));
    }

    /// <summary>CR 505.1b. The second main of your turn, including an inserted main when it is second.</summary>
    internal static ITriggerCondition OnSecondMainBegin(Player controller) =>
        new EventTriggerCondition<Majik.Core.Events.StepStartedEvent>((e, ability) =>
            e.StepType == Majik.Core.StateMachine.StepStateType.PostCombatMain
            && ReferenceEquals(e.Player, You(ability, controller))
            && e.Player.Game?.Services.Registries.AdditionalCombats.IsSecondMain != false);

    /// <summary>#4225 — "you" for <paramref name="ability"/> now: its source
    /// permanent's controller (CR 108.4); once it has left the battlefield, the
    /// player who controlled it as it left (CR 603.10a: a condition that looks
    /// back at what left with it judges "you control" by that player, #5248);
    /// else <paramref name="builtFor"/>.</summary>
    internal static Player You(ITriggeredAbility? ability, Player builtFor) =>
        (ability as TriggeredAbility)?.ControllerNow() ?? builtFor;

    /// <summary>
    /// CR 119.3 — "Whenever you gain life, …" trigger. Fires on
    /// <see cref="LifeChangedEvent"/> where <paramref name="player"/>
    /// matches the event's player AND the life total strictly increased
    /// (NewLife &gt; PreviousLife). Used by Heliod, Sun-Crowned's lifegain
    /// trigger and other "whenever you gain life" effects.
    /// </summary>
    public static ITriggerCondition OnLifeGainedByPlayer(Player player)
    {
        if (player == null) throw new ArgumentNullException(nameof(player));
        // "You" is the ability's controller as the life is gained (CR 109.5).
        return OnLifeGained((p, ability) => ReferenceEquals(p, You(ability, player)));
    }

    /// <summary>
    /// CR 119.3 / CR 109.5 — "Whenever an opponent gains life, …" trigger. The
    /// opponent-scoped mirror of <see cref="OnLifeGainedByPlayer"/>: fires on
    /// <see cref="LifeChangedEvent"/> where the player is on the opposing side
    /// from <paramref name="controller"/> (CR 102.2–4) and the life total strictly increased
    /// (NewLife &gt; PreviousLife — life *gain*, not life loss). Models the
    /// Kavu Predator / "whenever an opponent gains life" punish family.
    /// </summary>
    public static ITriggerCondition OnLifeGainedByOpponent(Player controller)
    {
        if (controller == null) throw new ArgumentNullException(nameof(controller));
        return OnLifeGained((p, ability) => ContextOpponents.AreOpposed(You(ability, controller), p), namesPlayer: true);
    }

    /// <summary>"Whenever [a player] gains life" (CR 119.9: once for each gain),
    /// the amount stamped as <see cref="TriggeredAbility.TriggeringAmount"/>.</summary>
    internal static ITriggerCondition OnLifeGained(Func<Player?, bool> who) =>
        OnLifeGained((p, _) => who(p));

    private static ITriggerCondition OnLifeGained(Func<Player?, ITriggeredAbility, bool> who, bool namesPlayer = false) =>
        new EventTriggerCondition<LifeChangedEvent>((e, ability) =>
        {
            if (e.NewLife <= e.PreviousLife || !who(e.Player, ability)) return false;
            if (ability is TriggeredAbility firing)
            {
                if (namesPlayer) firing.SetTriggeringPlayer(e.Player);
                firing.SetTriggeringAmount(e.NewLife - e.PreviousLife);
            }
            return true;
        });

    /// <summary>"Whenever [a player] loses life" (CR 119.3), the player and the
    /// amount stamped as <see cref="TriggeredAbility.TriggeringPlayer"/> and
    /// <see cref="TriggeredAbility.TriggeringAmount"/>.</summary>
    internal static ITriggerCondition OnLifeLost(Func<Player?, bool> who) =>
        new EventTriggerCondition<LifeChangedEvent>((e, ability) =>
        {
            if (e.NewLife >= e.PreviousLife || !who(e.Player)) return false;
            if (ability is TriggeredAbility fired)
            {
                fired.SetTriggeringPlayer(e.Player);
                fired.SetTriggeringAmount(e.PreviousLife - e.NewLife);
            }
            return true;
        });

    /// <summary>
    /// CR 701.42 — "Whenever you surveil, …" trigger. Fires on
    /// <see cref="SurveilEvent"/> where <paramref name="player"/>
    /// matches the surveiling player. Used by Ledger Shredder's
    /// "Whenever Ledger Shredder surveils, put a +1/+1 counter on it"
    /// (where "you surveil" and "Ledger Shredder surveils" coincide
    /// because the surveil is always controller-scoped) and the
    /// surveil-payoff family generally.
    /// </summary>
    public static ITriggerCondition OnSurveil(Player player)
    {
        if (player == null) throw new ArgumentNullException(nameof(player));
        return new EventTriggerCondition<SurveilEvent>((e, ability) =>
            ReferenceEquals(e.Player, You(ability, player)));
    }

    /// <summary>
    /// "Whenever you discard a card, …" (CR 701.9a): once for each card, a discard exiled by madness or a
    /// replacement included, that card the firing's <see cref="TriggeredAbility.TriggeringObject"/>. "You" is the
    /// ability's controller as the card is discarded (CR 109.5).
    /// </summary>
    public static ITriggerCondition YouDiscard() =>
        DiscardOf((e, ability) => ReferenceEquals(e.Player, You(ability, ability.Controller!)));

    /// <summary>"Whenever an opponent discards a card, …": <see cref="YouDiscard"/> for every player but the
    /// ability's controller (CR 102.2).</summary>
    public static ITriggerCondition AnOpponentDiscards() =>
        DiscardOf((e, ability) => ContextOpponents.AreOpposed(You(ability, ability.Controller!), e.Player));

    private static ITriggerCondition DiscardOf(Func<DiscardedEvent, ITriggeredAbility, bool> who) =>
        new EventTriggerCondition<DiscardedEvent>((e, ability) =>
        {
            if (!who(e, ability)) return false;
            if (ability is TriggeredAbility fired)
            {
                fired.SetTriggeringPlayer(e.Player);
                if (e.Card is Card card && e.DiscardedObject is { } named) fired.SetTriggeringObject(card, named);
            }
            return true;
        });

    /// <summary>
    /// "Whenever you discard one or more [cards], …" (CR 603.2c): once for the cards one event discards,
    /// however many. The firing remembers their number (<see cref="TriggeredAbility.TriggeringAmount"/>) and
    /// the objects the discard made (<see cref="TriggeredAbility.TriggeringObjects"/>). "You" is the ability's
    /// controller as they are discarded (CR 109.5).
    /// </summary>
    /// <param name="cards">Which cards count; every card when null.</param>
    public static BatchedTriggerCondition YouDiscardOneOrMore(Func<ICard, bool>? cards = null) =>
        PlayerDiscardsOneOrMore(TriggerPlayer.You, cards, namesObjects: true);

    internal static BatchedTriggerCondition PlayerDiscardsOneOrMore(
        TriggerPlayer who, Func<ICard, bool>? cards = null, bool namesObjects = false) =>
        BatchedTriggerCondition.On<DiscardedEvent>(
            (e, ability) => (who switch
            {
                TriggerPlayer.You => ReferenceEquals(e.Player, You(ability, ability.Controller!)),
                TriggerPlayer.AnOpponent => ContextOpponents.AreOpposed(You(ability, ability.Controller!), e.Player),
                TriggerPlayer.APlayer => true,
                _ => false,
            }) && cards?.Invoke(e.Card) != false,
            (e, firing) =>
            {
                List<TriggeringObject>? objects = namesObjects ? [] : null;
                var amount = 0;
                foreach (var discard in e.Together.Of(e.Player))
                {
                    if (cards?.Invoke(discard.Card) == false) continue;
                    amount++;
                    if (objects is not null && discard.Card is Card card && discard.DiscardedObject is { } named)
                        objects.Add(new TriggeringObject(card, named));
                }
                firing.SetTriggeringPlayer(e.Player);
                firing.SetTriggeringAmount(amount);
                if (objects is not null) firing.SetTriggeringObjects(objects.AsReadOnly());
            });

    /// <summary>"Whenever one or more players discard one or more cards, …" (CR 603.2c): once for the whole
    /// event, the number of cards discarded in it the firing's amount.</summary>
    public static BatchedTriggerCondition OneOrMorePlayersDiscard() =>
        new(new EventTriggerCondition<DiscardedEvent>((e, ability) =>
        {
            (ability as TriggeredAbility)?.SetTriggeringAmount(e.Together.Discards.Count);
            return true;
        }))
        {
            AcrossPlayers = true,
        };

    /// <summary>
    /// CR 118.8 / CR 119.4 — "Whenever you pay life, …" trigger. Fires on
    /// <see cref="LifePaidEvent"/> where <paramref name="player"/> matches the
    /// paying player (CR 109.5 — "you"). Distinct from a "whenever you lose
    /// life" / "whenever you gain life" gate over <see cref="LifeChangedEvent"/>:
    /// this fires ONLY on a life PAYMENT (a cost — CR 118.8), never on burn /
    /// drain / an effect's "lose N life". The producer-side primitive a future
    /// "whenever you pay life …" payoff consumes.
    /// </summary>
    public static ITriggerCondition OnLifePaid(Player player)
    {
        if (player == null) throw new ArgumentNullException(nameof(player));
        return new EventTriggerCondition<LifePaidEvent>((e, ability) =>
            ReferenceEquals(e.Player, You(ability, player)));
    }

    /// <summary>
    /// CR 118.8 / CR 119.4 — "Whenever a player pays life, …" trigger. The
    /// any-player mirror of <see cref="OnLifePaid(Player)"/>: fires on every
    /// <see cref="LifePaidEvent"/> regardless of who paid. The producer-side
    /// primitive a symmetric "whenever a player pays life …" payoff consumes.
    /// </summary>
    public static ITriggerCondition OnAnyPlayerPaysLife()
    {
        return new EventTriggerCondition<LifePaidEvent>((_, _) => true);
    }

    /// <summary>
    /// CR 603.1 + CR 701.16 + CR 109.5 — "Whenever an opponent sacrifices
    /// a [type] permanent, …" trigger. Fires on the dedicated
    /// <see cref="PermanentSacrificedEvent"/> (published by the bus-aware
    /// sacrifice paths — cost / edict / land-binder / token self-sac) when
    /// the <see cref="PermanentSacrificedEvent.SacrificingPlayer"/> is NOT
    /// <paramref name="controller"/> (every other player in the game is an
    /// opponent — CR 102.1). The opponent-scoped mirror of a "whenever you
    /// sacrifice …" clause; this is the producer-side primitive the
    /// Blood-Artist-on-opponent-sac / It-That-Betrays / Vengeful-Tracker
    /// payoff family consumes.
    ///
    /// <para>
    /// When <paramref name="ofType"/> is supplied the sacrificed permanent
    /// must have that card type ("sacrifices an <b>artifact</b>" — Vengeful
    /// Tracker; "sacrifices a <b>creature</b>" — Blood Artist-on-opponent
    /// shape). When null any permanent type matches ("sacrifices a
    /// permanent"). The type is the one the permanent had as it was
    /// sacrificed (CR 603.10a), not that of the card in the graveyard.
    /// </para>
    ///
    /// <para>
    /// This predicate does NOT filter on
    /// <see cref="PermanentSacrificedEvent.WasToken"/> — "an opponent
    /// sacrifices an artifact/permanent" fires on a token just the same
    /// (Vengeful Tracker, Blood Artist). A "nontoken permanent" clause (It
    /// That Betrays — which must pull the card back out of the graveyard,
    /// impossible for a token per CR 111.7) adds that filter on top of this
    /// predicate.
    /// </para>
    /// </summary>
    public static ITriggerCondition OnOpponentSacrifices(
        Player controller, CardType? ofType = null)
    {
        if (controller == null) throw new ArgumentNullException(nameof(controller));
        return OnSacrifice((e, ability) =>
            ContextOpponents.AreOpposed(You(ability, controller), e.SacrificingPlayer)
            && (ofType is null || e.LkiHasType(ofType.Value)));
    }

    /// <summary>
    /// CR 603.1 + CR 701.16 + CR 700.6 — "Whenever a player sacrifices a
    /// [type] permanent, …" trigger. The <b>any-player</b> sibling of
    /// <see cref="OnOpponentSacrifices(Player, CardType?)"/>: fires on the
    /// dedicated <see cref="PermanentSacrificedEvent"/> off EVERY player's
    /// sacrifice — including the controller's own (CR 700.6 "a player" is
    /// unrestricted) — so there is NO controller scoping. The producer-side
    /// primitive the Mayhem Devil ("a player sacrifices a permanent") /
    /// Mortician Beetle ("a player sacrifices a creature") family consumes.
    ///
    /// <para>
    /// When <paramref name="ofType"/> is supplied the sacrificed permanent must
    /// have that card type ("sacrifices a <b>creature</b>" — Mortician Beetle).
    /// When null any permanent type matches ("sacrifices a permanent" — Mayhem
    /// Devil). The type is the one the permanent had as it was sacrificed
    /// (CR 603.10a). This predicate does NOT filter on
    /// <see cref="PermanentSacrificedEvent.WasToken"/> — both Mayhem Devil and
    /// Mortician Beetle fire on a sacrificed token just the same.
    /// </para>
    /// </summary>
    public static ITriggerCondition OnAnyPlayerSacrifices(CardType? ofType = null)
    {
        return OnSacrifice((e, _) =>
            ofType is null || e.LkiHasType(ofType.Value));
    }

    /// <summary>
    /// CR 121 / CR 603.6 — "Whenever one or more +1/+1 counters are put on a
    /// permanent you control, …" trigger. Fires on
    /// <see cref="CounterAddedEvent"/> where the event's
    /// <see cref="CounterAddedEvent.Controller"/> matches
    /// <paramref name="controller"/> AND the placed counter type matches
    /// <paramref name="type"/>. Used by Animation Module's "may pay {1} →
    /// Servo token" rider (CR 603.1) and the broader counters-matter
    /// payoff family (Conclave Mentor, Winding Constrictor's symmetric
    /// rider). Fires once per <see cref="CounterAddedEvent"/> regardless of
    /// count — one per <see cref="Majik.Core.Services.CountersService.Add"/>
    /// call, and one per kind a permanent enters with (CR 122.6). The printed
    /// "one or more" floor is implicit (published only when amount &gt; 0).
    /// </summary>
    public static ITriggerCondition OnCounterAddedToPermanentYouControl(
        Player controller, Majik.Core.Counters.CounterType type)
    {
        if (controller == null) throw new ArgumentNullException(nameof(controller));
        if (type == null) throw new ArgumentNullException(nameof(type));
        return new EventTriggerCondition<CounterAddedEvent>((e, ability) =>
            ReferenceEquals(e.Controller, You(ability, controller))
            && e.CounterType == type);
    }
}
