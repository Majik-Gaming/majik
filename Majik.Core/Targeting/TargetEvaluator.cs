using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Targeting;

/// <summary>
/// Who is choosing or holding a target, and for what: the controller of the
/// spell or ability (CR 115.1, 601.2c, 602.2b, 603.3d), its
/// <paramref name="Source"/> (the spell's card, or the ability or its source,
/// whose qualities protection and "hexproof from" read, CR 702.11e, 702.16b),
/// whether the source is the card of a spell being cast or resolving (a spell
/// can't target itself, CR 115.5) and the X announced for it (CR 601.2b).
/// </summary>
public sealed record TargetChooser(Player Controller, object? Source = null, bool SourceIsSpell = false, int? X = null)
{
    /// <summary>The spell object itself, when it is on the stack (CR 115.5: it
    /// can't target itself). Compared by object, not by card: a copy shares its
    /// card with the spell it copies and may target that spell (CR 707.10).
    /// When unset, <see cref="SourceIsSpell"/> compares the card (a spell being
    /// cast is the only spell with that card).</summary>
    public object? Self { get; init; }

    /// <summary>A triggered ability's "that player" for this firing
    /// (<see cref="SelectorView.ThatPlayer"/>).</summary>
    public Player? ThatPlayer { get; init; }

    /// <summary>A triggered ability's defending player for this firing (CR 508.5, 802.2a).</summary>
    internal Player? DefendingPlayer { get; init; }

    /// <summary>The announced mana value of the spell that caused this firing.</summary>
    internal int? TriggeringSpellManaValue { get; init; }

    /// <summary>The source object when the ability entered the stack (CR 400.7, 707.10b).</summary>
    internal ObjectRef? SourceObject { get; init; }

    /// <summary>The number of the event that caused this firing, "that much" (CR 603.2, 608.2h): damage, life or a
    /// count. A forecast of a firing that has not happened gives the number it expects; with none, a bound that reads it
    /// finds no candidate (CR 603.3d).</summary>
    internal int? EventAmount { get; init; }

    internal static TargetChooser ForTrigger(TriggeredAbility trigger) =>
        new(trigger.Controller, trigger.Source as ICard, X: trigger.Firing.CastX ?? 0)
        {
            Self = trigger,
            SourceObject = trigger.SourceObject,
            ThatPlayer = trigger.TriggeringPlayer,
            DefendingPlayer = trigger.DefendingPlayer,
            TriggeringSpellManaValue = trigger.TriggeringSpellManaValue,
            EventAmount = trigger.TriggeringAmount,
        };
}

/// <summary>
/// #4601 (structural step 7.4) — the one evaluation of a
/// <see cref="TargetSpec"/>. Every place the engine asks about a target reads
/// it from here:
/// <list type="bullet">
///   <item>the candidates a spell or ability offers as it is cast, activated or
///   put on the stack (CR 601.2c, 602.2b, 603.3d), which are also exactly what
///   the prompt carries and so what a client highlights
///   (<see cref="TargetCollection.CollectAsync"/>);</item>
///   <item>whether it can be cast or activated at all, as far as its targets go
///   (the dry run, <see cref="TargetFeasibility"/>);</item>
///   <item>whether a chosen target is still legal as the spell or ability
///   resolves (CR 608.2b): <see cref="StillLegal(TargetSpec, HeldTarget, GameContext?, TargetChooser)"/>, used by every spell and
///   every activated, loyalty and triggered ability on the stack.</item>
/// </list>
/// <para>A candidate is an object the spec's <see cref="TargetSpec.Filter"/>
/// picks out that the chooser can target (CR 115.4: hexproof, shroud,
/// protection, <see cref="TargetCandidateService.IsTargetableBy"/>), that is
/// of the kind the phrase names (<see cref="TargetCandidateService.IsLegalChoice"/>),
/// that is not the spell itself (CR 115.5) and, for "another", not the source.
/// The rules relating one requirement's targets to another's ("any other
/// target", "that player controls") are applied by the collection on top of
/// this pool (CR 601.2c).</para>
/// <para><c>TargetSpecGuardTests</c> fails when target legality is evaluated
/// anywhere else.</para>
/// </summary>
public static class TargetEvaluator
{
    /// <summary>The candidates for <paramref name="spec"/> as
    /// <paramref name="chooser"/> sees <paramref name="game"/> now.</summary>
    public static IReadOnlyList<object> Candidates(TargetSpec spec, GameContext game, TargetChooser chooser) =>
        Candidates(spec, game, chooser, announcement: false);

    internal static IReadOnlyList<object> Candidates(
        TargetSpec spec, GameContext game, TargetChooser chooser, bool announcement, IReadOnlyList<object>? candidates = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(chooser);
        var pool = candidates ?? Pool(spec, game, chooser);
        var stack = announcement && spec.Filter is (ObjectsSelector or CustomSelector)
            && chooser.Controller.Game is { Players.Count: > 2, HasDepartures: true } live
            ? live.Services.Stack : null;
        List<object>? kept = null;
        for (var i = 0; i < pool.Count; i++)
        {
            var candidate = pool[i];
            var admitted = Admits(spec, candidate, chooser) && (stack is null || candidate switch
            {
                Card card => !card.HasLeftTheGame,
                Majik.Core.Stack.IStackObject stackObject => stack.Contains(stackObject),
                _ => true,
            });
            if (admitted && kept is null) continue;
            if (kept is null)
            {
                kept = new List<object>(pool.Count);
                for (var j = 0; j < i; j++) kept.Add(pool[j]);
            }
            if (admitted) kept.Add(pool[i]);
        }
        return kept ?? pool;
    }

    // A permanent stays in its owner's battlefield collection when its controller changes (CR 110.2).
    // Group a single candidate scan by effective controller, also when a copy has a different caster.
    internal static ILookup<Guid, object> ByController(TargetSpec unbound, GameContext game, TargetChooser chooser) =>
        Candidates(unbound, game, chooser)
            .OfType<Permanent>()
            .Where(permanent => permanent is { IsPresentOnBattlefield: true, HasLeftTheGame: false }
                && (permanent.Controller ?? permanent.Owner) is { IsInGame: true })
            .ToLookup(permanent => (permanent.Controller ?? permanent.Owner)!.Id, permanent => (object)permanent);

    /// <summary>The objects the spec's filter picks out, before the per-object
    /// checks (<see cref="Admits"/>). The collection unions this with the
    /// earlier requirement's pool for "any other target".</summary>
    public static IReadOnlyList<object> Pool(TargetSpec spec, GameContext game, TargetChooser chooser)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var view = new SelectorView(game, chooser.Controller, chooser.X)
        {
            Source = chooser.Source,
            SourceObject = chooser.SourceObject,
            ThatPlayer = chooser.ThatPlayer,
            DefendingPlayer = chooser.DefendingPlayer,
            TriggeringSpellManaValue = chooser.TriggeringSpellManaValue,
        };
        return spec.Filter is GraveyardManaValueSelector live ? live.Select(view, chooser.EventAmount) : SelectFrom(spec.Filter, view);
    }

    internal static IReadOnlyList<object> SelectFrom(Selector filter, SelectorView view)
    {
        if (filter is ZoneSelector { Zone: ZoneType.Graveyard } graveyard)
            return SelectGraveyard(graveyard, view);
        if (filter is not ZoneSelector { Zone: ZoneType.Battlefield } battlefield) return filter.Select(view);
        var scope = new Effects.LiveScope(view.SourceCard as Permanent, view.Viewer, view.Viewer.Game?.Services.Effects)
            { TargetSource = view.SourceObject };
        return [.. view.Game.AllPlayers.SelectMany(player => player.Zones.Battlefield.GetCards().OfType<Permanent>())
            .Where(permanent => Effects.LiveDefinition.Matches(battlefield.Filter, scope, permanent))];
    }

    /// <summary>Whether one of <paramref name="pool"/> (the spec's <see cref="Pool"/>) is a candidate that
    /// <paramref name="where"/> holds for: it stops at the first.</summary>
    internal static bool AnyCandidate(
        TargetSpec spec, IReadOnlyList<object> pool, TargetChooser chooser, Func<object, bool> where)
    {
        foreach (var candidate in pool)
            if (where(candidate) && Admits(spec, candidate, chooser)) return true;
        return false;
    }

    internal static IReadOnlyList<object> SelectGraveyard(ZoneSelector selector, SelectorView view, int? maximum = null)
    {
        // The mana value is compared with the signed bound (CR 107.1b).
        if (maximum is < 0) return [];
        List<object>? selected = null;
        if (selector.IsOwnedGraveyard)
            Scan(view.Viewer);
        else if (selector.Graveyard == GraveyardTargetScope.DefendingPlayer)
        {
            if (view.DefendingPlayer is { IsInGame: true } defending) Scan(defending);
        }
        else if (selector.Graveyard == GraveyardTargetScope.TriggeringPlayer)
        {
            if (view.ThatPlayer is { IsInGame: true } named) Scan(named);
        }
        else
            for (var seat = 0; seat < view.Game.AllPlayers.Count; seat++)
                Scan(view.Game.AllPlayers[seat]);
        return selected ?? (IReadOnlyList<object>)[];

        void Scan(Player owner)
        {
            if (!owner.IsInGame || selector.Graveyard == GraveyardTargetScope.Opponent
                && !CardData.ContextOpponents.AreOpposed(view.Viewer, owner)) return;
            var cards = owner.Zones.Graveyard.CardsView;
            for (var i = 0; i < cards.Count; i++)
                if (MatchesGraveyard(selector, cards[i], view.Viewer, maximum))
                    (selected ??= []).Add(cards[i]);
        }
    }

    private static bool MatchesGraveyard(ZoneSelector selector, object candidate, Player viewer, int? maximum = null) =>
        candidate is Card { Zone: ZoneType.Graveyard, HasLeftTheGame: false } card && card is not Permanent { IsToken: true }
        && Effects.LiveDefinition.Matches(selector.Filter, new Effects.LiveScope(null, viewer, null), card)
        && (maximum is null || CurrentCharacteristics.ManaValue(card) <= maximum);

    private static bool MatchesBoundGraveyard(GraveyardManaValueSelector bound, object candidate, GameContext? game,
        TargetChooser chooser) =>
        MatchesGraveyard(bound.Basis, candidate, chooser.Controller,
            bound.ReadMaximum(game, chooser.Controller, chooser.Source as ICard, chooser.SourceObject, chooser.EventAmount));

    /// <summary>The per-object half of the evaluation: the chooser can target
    /// <paramref name="o"/> (CR 115.4, 702.11, 702.16, 702.18), it is of the kind
    /// the phrase names when the phrase is the filter (CR 115.1), it is not the spell itself (CR 115.5) and,
    /// for "another", not the source.</summary>
    public static bool Admits(TargetSpec spec, object o, TargetChooser chooser)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(o);
        if (spec.Filter is AnnouncedXSelector bounded)
            return (chooser.X is not { } x || bounded.Comparison.Includes(o, x))
                && Admits(spec with { Filter = bounded.Basis }, o, chooser with { X = null });
        if (chooser.X is { } announced && spec.Filter is DescribedSelector { Comparison: { } comparison }
            && !comparison.Includes(o, announced)) return false;
        if (chooser.Self is not null ? ReferenceEquals(o, chooser.Self)
            : chooser.SourceIsSpell && chooser.Source is not null
              // CR 601.2a — nor its card, which has left its graveyard for the stack when targets are chosen: the
              // offer asks while it is still there.
              && (ReferenceEquals(o, chooser.Source)
                  || o is Majik.Core.Spells.ISpell self && ReferenceEquals(self.Card, chooser.Source))) return false;
        if (spec.Rules.NotItsSource && (chooser.SourceObject is { } origin && o is Card card
            ? card.Ref == origin || BecameInAGraveyard(card, origin) : ReferenceEquals(o, chooser.Source))) return false;
        // "Other than that creature": the object the firing ability's event names (CR 400.7).
        if (spec.Rules.NotTheEventObject && (chooser.Self as TriggeredAbility)?.TriggeringObject?.Object is { } named
            && o is Card { } subject && subject.Ref == named)
            return false;
        if (spec.EachOpponent && (o is not Permanent { IsPresentOnBattlefield: true, HasLeftTheGame: false } permanent
            || (permanent.Controller ?? permanent.Owner) is not { IsInGame: true } seat
            || !ReferenceEquals(seat.Game, chooser.Controller.Game)
            || (spec.OpponentSeat is { } id ? seat.Id != id : !CardData.ContextOpponents.AreOpposed(chooser.Controller, seat))))
            return false;
        if (!CanTarget(o, chooser)) return false;
        if (spec.Filter is CastManaValuePermanentSelector capped)
            return capped.Matches(o, chooser);
        if (spec.Filter is TriggeringPlayerPermanentSelector triggered)
            return triggered.Matches(o, chooser.ThatPlayer);
        if (spec.Filter is DefendingPlayerPermanentSelector defending)
            return defending.Matches(o, chooser.DefendingPlayer);
        if (spec.Filter is CombatDamagedPlayerSelector)
            return o is Player { HasLost: false };
        if (spec.Filter is SpellSelector spells)
            return spells.Matches(o, chooser.Controller, chooser.X);
        if (spec.Filter is ZoneSelector { Zone: ZoneType.Graveyard } graveyard)
            return MatchesGraveyard(graveyard, o, chooser.Controller) && o is Card { Owner: { IsInGame: true } owner }
                && (graveyard.Graveyard switch
                {
                    GraveyardTargetScope.Opponent => CardData.ContextOpponents.AreOpposed(chooser.Controller, owner),
                    GraveyardTargetScope.DefendingPlayer => ReferenceEquals(owner, chooser.DefendingPlayer),
                    GraveyardTargetScope.TriggeringPlayer => ReferenceEquals(owner, chooser.ThatPlayer),
                    _ => true,
                });
        if (spec.Filter is StackObjectSelector stackObjects)
            return StackObjectSelector.Matches(o, stackObjects.Kinds);
        if (spec.Filter is DamageTargetExceptSelector damage)
            return damage.Matches(o);
        if (spec.Filter is SpellOrPermanentSelector alternatives)
            return alternatives.Matches(o, chooser);
        // CR 115.1 — the kind the phrase names. A gathered or fixed pool is the
        // filter itself (a card's own pool may hold what the phrase reader does
        // not model), so the phrase is read only when it is the filter.
        return spec.Filter is ZoneSelector { Zone: ZoneType.Battlefield or ZoneType.Graveyard }
            or GraveyardManaValueSelector or CustomSelector or ObjectsSelector or DefendingPlayerSelector
            || TargetCandidateService.IsLegalChoice(o, spec.Description, chooser.Controller);
    }

    // CR 400.7e, 603.10a: the card a permanent became as it left for the graveyard is what its ability's own words mean, so
    // "another target ... card" leaves it out. A card that has moved again since is another object (CR 400.7).
    private static bool BecameInAGraveyard(Card card, ObjectRef origin) =>
        card.Zone == ZoneType.Graveyard && card.Ref.CardId == origin.CardId && card.Ref.Incarnation == origin.Incarnation + 1;

    internal static bool CanTarget(object target, TargetChooser chooser) =>
        TargetCandidateService.IsTargetableBy(target, chooser.Controller, SourceForTargetability(chooser));

    private static object? SourceForTargetability(TargetChooser chooser)
    {
        // CR 707.10c: a copy shares its card with the original, whose own change of color is not the copy's.
        if (chooser.SourceIsSpell && chooser.Self is Spell spell && (spell.ColorState is not null || spell.IsCopy)) return spell;
        if (chooser.SourceIsSpell || chooser.Source is not Card card || chooser.SourceObject is not { } source
            || card.Ref == source) return chooser.Source;

        // CR 608.2b, 702.16b: check qualities of the exact departed source of the ability.
        if (card.Memory?.Of(source) is { Zone: Zones.ZoneType.Battlefield } departed) return departed;

        // CR 708.8: an object turned face up may have a different card representing it.
        return chooser.Controller.Game?.TryGet(source) ?? card;
    }

    /// <summary>Whether <paramref name="target"/> is a candidate for
    /// <paramref name="spec"/> now (the same evaluation as
    /// <see cref="Candidates"/>).</summary>
    public static bool IsCandidate(TargetSpec spec, object target, GameContext game, TargetChooser chooser)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!Admits(spec, target, chooser)) return false;
        if (spec.Filter is GraveyardManaValueSelector bound)
            return MatchesBoundGraveyard(bound, target, game, chooser);
        if (spec.OpponentSeat is not null && spec.Filter is ZoneSelector battlefield && target is Permanent permanent)
            return MatchesBattlefield(battlefield, permanent, chooser);
        if (spec.Filter is StackObjectSelector)
            return target is Majik.Core.Stack.IStackObject entry && game.Stack.Contains(entry);
        if (spec.Filter is ZoneSelector { Zone: ZoneType.Graveyard })
            return target is Card { Owner: { } owner } && game.AllPlayers.Contains(owner);
        return Pool(spec, game, chooser).Any(c => Majik.Core.Stack.StackEntry.SameTarget(c, target));
    }

    /// <summary>
    /// CR 608.2b — whether <paramref name="target"/>, chosen for
    /// <paramref name="spec"/>, is still legal as its spell or ability
    /// resolves: it is still the object that was chosen (CR 400.7,
    /// <see cref="HeldTarget.Current"/>) and that object is still a candidate
    /// (<see cref="IsCandidate"/>), judged now for the spell's or ability's
    /// controller.
    /// </summary>
    public static bool StillLegal(TargetSpec spec, HeldTarget target, GameContext? game, TargetChooser chooser)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Current is { } now && StillLegal(spec, now, game, chooser);
    }

    /// <summary>
    /// The second half of <see cref="StillLegal(TargetSpec, HeldTarget, GameContext?, TargetChooser)"/>,
    /// for an object a spell or ability has already resolved its target to (what
    /// its effects are handed) and for a prospective new target (CR 115.7):
    /// still a candidate. With no game to judge in (a direct resolution outside
    /// a game) only the per-object half applies.
    /// </summary>
    public static bool StillLegal(TargetSpec spec, object target, GameContext? game, TargetChooser chooser)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(target);
        if (target is Majik.Core.Spells.IllegalTarget) return false;
        if (game is not null) return IsCandidate(spec, target, game, chooser);
        if (spec.Filter is GraveyardManaValueSelector live)
            return Admits(spec, target, chooser) && MatchesBoundGraveyard(live, target, game, chooser);
        var filter = spec.Filter is AnnouncedXSelector bounded ? bounded.Basis : spec.Filter;
        return Admits(spec, target, chooser)
            && (filter is not ZoneSelector { Zone: ZoneType.Graveyard } graveyard || MatchesGraveyard(graveyard, target, chooser.Controller))
            && (spec.OpponentSeat is null || filter is not ZoneSelector battlefield
                || target is Permanent permanent && MatchesBattlefield(battlefield, permanent, chooser));
    }

    /// <summary>
    /// The dry run for one requirement (CR 601.2c, 602.2b): at least
    /// <see cref="TargetSpec.Min"/> candidates exist. "Up to" needs none.
    /// </summary>
    public static bool HasEnough(TargetSpec spec, GameContext game, TargetChooser chooser) =>
        spec.Min <= 0 || Enough(spec, Candidates(spec, game, chooser));

    internal static bool Enough(TargetSpec spec, IReadOnlyList<object> candidates) =>
        (spec is { Max: > 1, Filter: ZoneSelector { UsesOneGraveyard: true } }
            ? TargetCandidateService.LargestGraveyard(candidates) : candidates.Count) >= spec.Min;

    /// <summary>
    /// CR 608.2b for an ability's targets as it resolves, by requirement: each
    /// slot's targets that are still legal, as the objects they are now, and
    /// whether the ability resolves at all. It does not when it has targets and
    /// every one of them is illegal; "up to" with none chosen still resolves.
    /// A target is illegal once it is no longer the object that was chosen
    /// (CR 400.7), whether or not a requirement was recorded for its slot.
    /// </summary>
    /// <param name="requests">The ability's requirements, one per slot.</param>
    /// <param name="chosen">The targets it holds.</param>
    public static (IReadOnlyList<IReadOnlyList<object>> Legal, bool Resolves) Recheck(
        IReadOnlyList<TargetRequest> requests,
        HeldTargets chosen,
        GameContext? game,
        TargetChooser chooser) => Recheck(requests, chosen, game, chooser, dividedSlot: null);

    /// <summary>CR 601.2d, 608.2b. The divided slot keeps its announced positions, including illegal targets.</summary>
    internal static (IReadOnlyList<IReadOnlyList<object>> Legal, bool Resolves) Recheck(
        IReadOnlyList<TargetRequest?> requests,
        HeldTargets chosen,
        GameContext? game,
        TargetChooser chooser,
        int? dividedSlot)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(chosen);
        var slots = chosen.Slots;
        var legal = new IReadOnlyList<object>[slots.Count];
        var anyChosen = false;
        var anyLegal = false;
        var changed = false;
        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (slot.Count > 0) anyChosen = true;
            var kept = new List<object>(slot.Count);
            foreach (var target in slot)
            {
                // The object it is now (CR 708.8: a card other than the one
                // chosen, for a permanent turned face up), if still legal.
                // A slot with no requirement recorded has nothing else to be judged by.
                if (target.Current is { } now && (i >= requests.Count
                    || requests[i] is { } request && StillLegal(request.Spec, now, game, chooser)
                    && (request.ControlledByRequest is not int by || by >= 0 && by < i
                        && slots[by].Any(first => ControlsLinkedTarget(first, now)))))
                {
                    kept.Add(now);
                    anyLegal = true;
                }
                else if (i == dividedSlot) kept.Add(Spells.IllegalTarget.Instance);
            }
            var asChosen = chosen.Chosen[i];
            if (kept.Count == slot.Count && kept.Count == asChosen.Count
                && kept.Zip(asChosen).All(p => ReferenceEquals(p.First, p.Second)))
            {
                legal[i] = asChosen;
                continue;
            }
            changed = true;
            legal[i] = kept;
        }
        return (changed ? legal : chosen.Chosen, !anyChosen || anyLegal);
    }

    /// <summary>
    /// As <see cref="Recheck(IReadOnlyList{TargetRequest}, HeldTargets, GameContext?, TargetChooser)"/>,
    /// for targets a resolving ability has already resolved to objects (the
    /// ones its effects were handed): each is judged by its requirement alone.
    /// </summary>
    public static (IReadOnlyList<IReadOnlyList<object>> Legal, bool Resolves) Recheck(
        IReadOnlyList<TargetRequest> requests,
        IReadOnlyList<IReadOnlyList<object>> chosen,
        GameContext? game,
        TargetChooser chooser)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(chosen);
        var legal = new IReadOnlyList<object>[chosen.Count];
        var anyChosen = false;
        var anyLegal = false;
        var changed = false;
        for (var i = 0; i < chosen.Count; i++)
        {
            var slot = chosen[i] ?? Array.Empty<object>();
            if (slot.Count > 0) anyChosen = true;
            if (i >= requests.Count)
            {
                // A slot with no requirement recorded: nothing to judge it by.
                legal[i] = slot;
                anyLegal |= slot.Count > 0;
                continue;
            }
            var spec = requests[i].Spec;
            var kept = slot.Where(t => t is not null && StillLegal(spec, t, game, chooser)).ToList();
            if (kept.Count != slot.Count) changed = true;
            anyLegal |= kept.Count > 0;
            legal[i] = kept.Count == slot.Count ? slot : kept;
        }
        return (changed ? legal : chosen, !anyChosen || anyLegal);
    }

    internal static bool ControlsLinkedTarget(HeldTarget first, object linked) =>
        linked is Permanent permanent && TargetCollection.ControllerNamedBy(permanent) is { } controller
        && ReferenceEquals(controller, LinkedController(first));

    // CR 608.2b,h, 707.10c. Keeping a target keeps its identity. A blink cannot
    // replace the named planeswalker's last controller with its new incarnation's.
    internal static Player? LinkedController(HeldTarget first)
    {
        if (first.Current is { } now) return TargetCollection.ControllerNamedBy(now);
        if (first.Object is not { } named || first.Chosen is not Card card) return null;
        // CR 702.26b,d, 608.2h: read the controller the named object had when it phased out or left.
        return ObjectViews.LastSeen(card, named)?.Controller;
    }

    private static bool MatchesBattlefield(ZoneSelector battlefield, Permanent permanent, TargetChooser chooser) =>
        Effects.LiveDefinition.Matches(battlefield.Filter, new Effects.LiveScope(
            chooser.Source as Permanent, chooser.Controller, chooser.Controller.Game?.Services.Effects)
            { TargetSource = chooser.SourceObject }, permanent);
}
