using Majik.Core.Costs;
using Majik.Core.Game.Offering;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.StateMachine;

namespace Majik.Core.Api;

/// <summary>
/// Narrows the priority-prompt command kinds to those that are at least
/// plausibly legal at this priority moment. Shared between
/// <see cref="RemoteAgent"/> (which surfaces the kinds to the wire
/// PromptDto so the portal can render the right UI) and
/// <see cref="Majik.Core.Game.PriorityLoop"/> (which consults the same
/// computation for its server-side auto-pass gate — Slice 5a).
///
/// <para>Holding the single source of truth here means the engine's
/// "is this a dead window?" test can't drift from the portal's
/// pass-only detection.</para>
///
/// <para>Conservative by design — false positives (offering a kind the
/// player can't actually use) are acceptable because the engine still
/// validates each submitted command; false negatives (hiding a kind
/// the player legitimately can use) would lock the user out and are
/// catastrophic. The bot path (BotPlayerAgent / Heuristic /
/// Deterministic) enumerates its own moves and does not consult these
/// kinds, so this narrowing is purely a UX hint for remote (human)
/// clients AND the engine's auto-pass detector.</para>
/// </summary>
public static class PriorityKinds
{
    /// <summary>
    /// Compute the legal command kinds at the given priority moment.
    /// <see cref="PassPriorityCommand"/> is always present (CR 117.4 —
    /// passing priority is a player's fundamental action).
    /// </summary>
    public static Type[] Build(GameContext ctx) => Build(ctx, offeredMana: null);

    internal static Type[] Build(GameContext ctx, bool? offeredMana)
    {
        // PassPriorityCommand is always legal — passing priority is a
        // player's fundamental action at every priority window (CR 117.4).
        var kinds = new List<Type>(3) { typeof(PassPriorityCommand) };

        var hand = ctx.Self.Zones.Hand.GetCards();
        var sorceryWindow = ctx.CurrentPhase is { } sorceryPhase && sorceryPhase.IsMain()
            && ReferenceEquals(ctx.Self, ctx.ActivePlayer)
            && ctx.Stack.IsEmpty;

        // CR 305.2 — lands are sorcery-speed-only, your-turn-only, and
        // stack-must-be-empty. ctx.LandPlayAvailable folds in the per-turn
        // drop cap (computed from the live LandDropTracker by the priority
        // loop), so we no longer over-include PlayLand once the drop is spent.
        // Over-including used to make the auto-pass gate + the fuzz harness
        // propose a land the loop only rejects — flooding logs every round.
        // A land an effect permits from elsewhere counts as one in hand.
        if (sorceryWindow && ctx.LandPlayAvailable
            && (hand.Any(c => CurrentCharacteristics.HasType(c, CardType.Land))
                || PlayPermissions.Lands(ctx.Self, ctx.AllPlayers, ctx.ActivePlayer).Any()))
        {
            kinds.Add(typeof(PlayLandCommand));
        }

        // CR 302.1 / 307.1 / 117.1a — spells need either sorcery speed
        // (own main + empty stack) or a spell that may be cast at instant
        // speed, asked of TimingRules as the cast itself asks it. Skip the
        // mana-source check entirely: the user might legitimately want
        // to float mana / activate a ritual first.
        var hasCastable = hand.Any(c => sorceryWindow
            // CR 716.3, 721.3 — an inset is a spell of its own, on a land too.
            ? !CurrentCharacteristics.HasType(c, CardType.Land) || c is Card { AdventureSpec: not null }
            : AnySpellAtInstantSpeed(c, ctx.Self));
        // So does a cast an effect permits from outside the hand (CR 601.3),
        // unless its cost can't be paid at all (CR 118.6): a standing
        // permission lists such a card for as long as it lasts.
        hasCastable = hasCastable
            || CastOptions.Permitted(ctx.Self, ctx).Any(o => !OfferedCostUnpayable(o, ctx.Self)
                && (sorceryWindow || OfferedSpellAtInstantSpeed(o, ctx.Self)))
            // CR 712.9 — the remote command selects the back land face through a cast option.
            || (sorceryWindow && ctx.LandPlayAvailable
                && PlayPermissions.Lands(ctx.Self, ctx.AllPlayers, ctx.ActivePlayer, backFace: true).Any());
        if (hasCastable)
        {
            kinds.Add(typeof(CastSpellCommand));
        }

        var battlefield = ctx.Self.Zones.Battlefield.GetCards();
        if (sorceryWindow && battlefield.OfType<Permanent>().Any(p =>
                RoomDoor.Offered(p, ctx, new Payments.ManaAvailability(Payments.PaymentContext.For(ctx.Self))).Any()))
            kinds.Add(typeof(UnlockDoorCommand));
        // CR 116.2b — at any priority, with no sorcery window: its own check, not the one above.
        if (CanTurnFaceUp(ctx)) kinds.Add(typeof(TurnFaceUpCommand));
        if (offeredMana ?? HasImmediateMana(ctx))
            kinds.Add(typeof(ActivateManaAbilityCommand));

        // CR 602.1a — non-mana activated abilities (fetchland sacrifice,
        // equip, planeswalker loyalty, "tap: do X", etc.). IActivatedAbility
        // doesn't expose a CanActivate predicate today, so apply a
        // conservative source-level narrowing: skip a source only when NONE of
        // its non-mana activated abilities is currently usable.
        //
        // A {T} cost (CR 302.6 / 605.3a) can't be paid by a TAPPED permanent or
        // a summoning-sick non-haste CREATURE (CR 302.6). But an ability with
        // NO {T} cost (Yawgmoth's "Pay 1 life, Sacrifice another creature";
        // any "{2}: do X") is usable even on a sick / tapped creature — the
        // earlier blanket skip wrongly hid those, so a sick Yawgmoth's
        // ActivateAbilityCommand was dropped and the activation 400'd. Narrow
        // per-ABILITY: an ability is "currently plausibly usable" unless it
        // taps its own (sick / already-tapped) source.
        var hasActivatedAbility = battlefield.Any(c =>
            c.Abilities.OfType<IActivatedAbility>()
                .Where(a => a is not IManaAbility)
                .Any(a => AbilityPlausiblyUsable(c, a)));
        // CR 113.6 / 602.1 — an ability that works from the hand or the
        // graveyard (cycling, channel) of a card Self owns there, when its
        // costs other than mana can be paid (the discard / exile cost checks
        // the zone); the mana is paid as for any activation (Payment).
        hasActivatedAbility = hasActivatedAbility
            || ctx.Self.Zones.Hand.GetCards().Concat(ctx.Self.Zones.Graveyard.GetCards())
                .Concat(ctx.Self.Zones.Command.GetCards()).Any(c =>
                c.Abilities.OfType<IActivatedAbility>()
                    .Where(a => a is not IManaAbility && ActivationZone.WorksFrom(a, c.Zone))
                    .Any(a => a.Costs.Where(cost => cost is not Majik.Core.Costs.ManaCostCost).All(cost => cost.CanPay(ctx.Self))));
        if (hasActivatedAbility || HasSharedActivation(ctx))
        {
            kinds.Add(typeof(ActivateAbilityCommand));
        }

        // CR 606.3 — loyalty abilities are sorcery-speed (own main phase,
        // empty stack), once-per-turn per planeswalker, and (for a minus
        // ability) require enough loyalty to pay the cost without dropping
        // below 0 (CR 606.5). Surface the loyalty-activation kind only when
        // the active player controls a planeswalker (or effective planeswalker)
        // with at least one CURRENTLY-activatable loyalty ability. LoyaltyAbility
        // .CanActivate() already wraps the once-per-turn + payability checks; the
        // sorcery-speed window is the same `sorceryWindow` gate the spell/land
        // kinds use. Excluding it outside that window stops the portal from
        // offering loyalty at instant speed / on a non-empty stack / on the
        // opponent's turn / when the cost can't be paid.
        if (sorceryWindow && battlefield.Any(c =>
                c.Abilities.OfType<LoyaltyAbility>().Any(la => la.CanActivate())))
        {
            kinds.Add(typeof(ActivateLoyaltyAbilityCommand));
        }

        return kinds.ToArray();
    }

    private static bool HasSharedActivation(GameContext ctx)
    {
        foreach (var player in ctx.AllPlayers)
        foreach (var card in player.Zones.Battlefield.CardsView)
        {
            if (card is not Permanent { IsPresentOnBattlefield: true }
                || ReferenceEquals(ActivationPermission.DefaultActivator(card), ctx.Self)
                || !ActivationPermission.MayInviteOthers(card)) continue;
            foreach (var ability in card.Abilities)
                if (ability is ActivatedAbility { AnyPlayerMayActivate: true } shared
                    && AbilityPlausiblyUsable(card, shared) && ActivationPermission.WhyNot(shared, ctx.Self) is null)
                    return true;
        }
        return false;
    }

    private static bool HasImmediateMana(GameContext ctx)
    {
        var dry = new OfferDryRun(ctx, layers: null);
        foreach (var player in ctx.AllPlayers)
        foreach (var card in player.Zones.Battlefield.CardsView)
            if (card is Permanent && ReferenceEquals(ActivationPermission.DefaultActivator(card), ctx.Self)
                && dry.HasImmediateMana(card))
                return true;
        return ctx.Self.ManaPaymentPermissions.Any(dry.HasImmediateMana);
    }

    private static bool CanTurnFaceUp(GameContext ctx)
    {
        Payments.ManaAvailability? mana = null;
        foreach (var player in ctx.AllPlayers)
        foreach (var card in player.Zones.Battlefield.CardsView)
        {
            if (card is not Permanent { IsFaceDown: true } hidden || (hidden.Controller ?? hidden.Owner) != ctx.Self)
                continue;
            mana ??= new Payments.ManaAvailability(Payments.PaymentContext.For(ctx.Self));
            if (TurnFaceUp.Offered(hidden, ctx, mana).Any()) return true;
        }
        return false;
    }

    /// <summary>
    /// True iff the only legal priority command at this moment is
    /// <see cref="PassPriorityCommand"/> — the engine has detected a
    /// "dead" priority window (no lands, spells, abilities to do).
    /// Used by <see cref="Majik.Core.Game.PriorityLoop"/>'s auto-pass
    /// gate. Mirrors the portal's <c>isPassOnlyPriorityPrompt</c>.
    /// </summary>
    public static bool IsPassOnly(Type[] kinds)
        => kinds.Length == 1 && kinds[0] == typeof(PassPriorityCommand);

    /// <summary>
    /// The window the engine passes for an auto-passing seat (phase stops and Full Control still
    /// show it): passing is the only command, or the step is the end of combat (CR 511.1), the stack
    /// is empty and all else offered is mana, with nothing to spend it on.
    /// </summary>
    internal static bool IsDeadWindow(GameContext ctx)
    {
        var kinds = Build(ctx);
        return IsPassOnly(kinds)
            || (ctx.CurrentPhase == StepStateType.EndOfCombat && ctx.Stack.IsEmpty
                && kinds.All(k => k == typeof(PassPriorityCommand) || k == typeof(ActivateManaAbilityCommand)));
    }

    /// <summary>
    /// Conservative per-ability narrowing for the <see cref="ActivateAbilityCommand"/>
    /// kind: the rules must allow the activation, and the source must be able
    /// to pay its {T} cost, if any. A tapped permanent or a summoning-sick
    /// creature without haste cannot pay that cost (CR 302.6).
    /// </summary>
    private static bool AbilityPlausiblyUsable(ICard source, IActivatedAbility ability)
    {
        if (ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(ability)) return false;
        var tapsSelf = ability.Costs.OfType<Majik.Core.Costs.AdditionalCost>().Any(c =>
            c.CostType == Majik.Core.Costs.AdditionalCostType.Tap
            && (c.Permanent == null || ReferenceEquals(c.Permanent, source)));
        if (!tapsSelf) return true; // no self-tap requirement — usable.

        if (source is Majik.Core.Cards.Permanent p && p.IsTapped) return false;
        // CR 302.6 — the engine's one summoning-sickness gate.
        return SummoningSicknessTapGate.CanTapForAbility(source);
    }

    /// <summary>CR 117.1a, 601.3e: whether some spell this card can be cast as may be cast at instant speed.
    /// Only a card with another spell than its printed one is read face by face.</summary>
    private static bool AnySpellAtInstantSpeed(ICard card, Player caster) =>
        AtInstantSpeed(card, caster)
        || (card is Card { AdventureSpec: not null } or Card { MdfcState: not null } || SplitCards.For(card) is not null
                || FaceDownCastCost.Of(card) is not null)
            && CastFaces.AnyFaceMeets(card, caster, face => AtInstantSpeed(face, caster));

    // CR 118.6 — judged on the spell that would be cast (a back face of a land, CR 712.6).
    private static bool OfferedCostUnpayable(CastOption option, Player caster)
    {
        var face = option.BackFace == true
            ? CastFaces.BackFace(option.Card, caster)
            : CastFaces.For(option.Card, option.Alternative);
        using var asCast = face is not null && option.Card is Card card ? card.ReadAsFace(face) : null;
        return UnpayableCost.Applies(option.Card, option.Alternative);
    }

    private static bool OfferedSpellAtInstantSpeed(CastOption option, Player caster)
    {
        var face = option.BackFace == true
            ? CastFaces.BackFace(option.Card, caster)
            : CastFaces.For(option.Card, option.Alternative);
        using var asCast = face is not null && option.Card is Card card ? card.ReadAsFace(face) : null;
        return AtInstantSpeed(option.Card, caster);
    }

    private static bool AtInstantSpeed(ICard spell, Player caster) =>
        !CurrentCharacteristics.HasType(spell, CardType.Land) && TimingRules.CanCastAtInstantSpeed(spell, caster);
}
