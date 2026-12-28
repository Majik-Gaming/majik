using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Phase 27 heuristic bot. Smarter than <see cref="DeterministicBotAgent"/>:
///
///   - Priority: if a land is in hand and a land drop is legal, plays it;
///     otherwise passes. (Spell-casting decision deferred — needs cost
///     evaluator + target selection, see remaining Phase 15.)
///   - Combat (attack): declares every non-sick untapped creature as an
///     attacker, swinging at the defender.
///   - Combat (block): for each attacker, blocks with the smallest creature
///     whose toughness strictly exceeds the attacker's assigned damage (a "safe"
///     block that doesn't lose the blocker). If no safe blocker exists,
///     doesn't block that attacker.
///
/// Everything else delegates to the default no-op behaviour from
/// <see cref="DeterministicBotAgent"/>.
/// </summary>
public sealed class HeuristicBotAgent : ICastJudgingAgent
{
    bool ICastJudgingAgent.WouldCast(GameContext game, ICard card) => CastJudge.WouldCast(game, card);

    // Cards the bot proposed to cast but that didn't actually leave hand
    // (no SpellDef match, target-fill failed, etc.). Cleared each turn —
    // if the bot picks something up next turn it might be castable then.
    private readonly HashSet<Guid> _failedThisTurn = new();
    private int _failedTurnNumber = -1;
    private Guid? _lastProposed;
    // The alternative cost of the cast last proposed, so the X it is asked for
    // next is chosen against that cast's total (CR 601.2f).
    private IAlternativeCost? _lastProposedAlternative;

    // Activated abilities the bot has already fired this turn. Prevents
    // infinite-activation loops in the priority pump.
    private readonly HashSet<Guid> _abilityFiredThisTurn = new();
    private Guid? _lastAbilityProposed;
    // What the sacrifice last proposed was judged by, until its target is asked for.
    private object? _aim;

    /// <summary>#3699 — the permanents the costs of the ability this bot last
    /// proposed will sacrifice. Its targets are chosen before those costs are
    /// paid (CR 602.2b, 601.2c), so they stay out of its picks while another
    /// legal target exists.</summary>
    private IReadOnlyList<Permanent> _sacrificedByActivation = Array.Empty<Permanent>();

    /// <summary>
    /// Optional probe that surfaces alternative-cost candidates per card
    /// (CR 118.9 — flashback, spectacle, evoke, pitch). When null, the bot
    /// only casts spells for their printed cost.
    /// </summary>
    private readonly IAlternativeCostProbe? _altCostProbe;
    private static readonly RuntimeExileCastAltCostProbe TimedExileCastProbe = new();

    /// <summary>
    /// Optional card-data lookup used to read per-card
    /// <see cref="BotIntent"/> for mana-hold + sequencing decisions. When
    /// null, the bot falls back to today's heuristics (every instant
    /// counts as reactive, no intent bias in priority sequencing).
    /// </summary>
    private readonly Majik.Core.CardData.ICardRepository? _cardRepository;

    /// <summary>
    /// Optional vanilla-shell tracker. When non-null, the bot calls
    /// <see cref="Majik.Core.Diagnostics.VanillaShellTracker.Notice"/> on
    /// every castable-spell enumeration touching a vanilla shell — once-
    /// per-game per name, the tracker emits a WARN + an
    /// <see cref="Majik.Core.Events.UnimplementedCardEncounteredEvent"/>.
    /// Cast-bid priority is also pushed below every implemented bid so
    /// the bot only proposes a vanilla shell when nothing else is in
    /// hand to cast.
    /// </summary>
    private readonly Majik.Core.Diagnostics.VanillaShellTracker? _vanillaTracker;

    public HeuristicBotAgent(
        IAlternativeCostProbe? altCostProbe = null,
        Majik.Core.CardData.ICardRepository? cardRepository = null,
        Majik.Core.Diagnostics.VanillaShellTracker? vanillaTracker = null)
    {
        _altCostProbe = altCostProbe;
        _cardRepository = cardRepository;
        _vanillaTracker = vanillaTracker;
    }

    public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct = default)
    {
        UpdateFailureMemos(ctx);
        _sacrificedByActivation = Array.Empty<Permanent>();
        _aim = null;

        // Sorcery window: own main phase, empty stack. Instant window: any
        // other priority opportunity worth reacting to. Outside both → pass.
        var sorceryWindow = ctx.CurrentPhase is { } p && p.IsMain()
            && ReferenceEquals(ctx.Self, ctx.ActivePlayer)
            && ctx.Stack.IsEmpty;
        var instantWindow = !sorceryWindow && IsReactiveWindow(ctx);
        var groupTapWindow = !instantWindow && ctx.CurrentPhase == Majik.Core.StateMachine.StepStateType.BeginningOfCombat
            && (GroupTapPolicy.MayActBeforeAttackers(ctx) || AttackProtectionPolicy.HasPotentialPlay(ctx));

        // Its own combat is for the changes that end in cleanup, which wait for it (TurnChangePolicy).
        if (!sorceryWindow && !instantWindow && !groupTapWindow)
            return Task.FromResult<PriorityAction>(
                ctx.CurrentPhase is Majik.Core.StateMachine.StepStateType.DeclareAttackers
                    or Majik.Core.StateMachine.StepStateType.DeclareBlockers
                && PickHighestPriorityCast(ctx, sorceryWindow: false, ownCombat: true) is { } trick
                && !BotLifePolicy.Refuses(trick, ctx.Self, ctx.AllPlayers, ctx.ActivePlayer) ? trick : PriorityAction.Pass);

        // 1. Land drop (sorcery-speed only) — CR 305.2 cap is enforced by
        //    PriorityLoop's LandDropTracker; we rely on the failed-proposal
        //    memo to avoid spinning on a rejected land.
        if (sorceryWindow && PickLandDrop(ctx) is { } landDrop)
        {
            return Task.FromResult<PriorityAction>(landDrop);
        }

        // CR 603.7: this activation has to resolve before the cast it is meant to copy.
        if (!groupTapWindow && PickNextCastCopy(ctx) is { } setup)
        {
            var action = new PriorityAction.ActivateAbility(setup, []);
            if (!BotLifePolicy.Refuses(action, ctx.Self))
            {
                _lastAbilityProposed = setup.Id;
                return Task.FromResult<PriorityAction>(action);
            }
        }

        // 2. Highest-priority affordable spell across hand+graveyard.
        if (PickHighestPriorityCast(ctx, sorceryWindow, groupTapOnly: groupTapWindow) is { } castAction
            && !BotLifePolicy.Refuses(castAction, ctx.Self, ctx.AllPlayers, ctx.ActivePlayer))
        {
            _aim = CreatureSacrificeActivationPolicy.AimOf(castAction, ctx);
            return Task.FromResult<PriorityAction>(castAction);
        }

        // 3. CR 602 activated-ability hook.
        var fired = PickActivatedAbility(ctx, groupTapWindow);
        if (fired != null
            && !BotLifePolicy.Refuses(new PriorityAction.ActivateAbility(fired, Array.Empty<object>()), ctx.Self))
        {
            _lastAbilityProposed = fired.Id;
            _station.Proposed(fired, ctx.Self);
            _sacrificedByActivation = [.. TargetPoolDefaults.SacrificedByCosts(fired), .. CreatureSacrificeActivationPolicy.NoTargetFor(fired, ctx)];
            var activation = new PriorityAction.ActivateAbility(fired, Array.Empty<object>());
            _aim = CreatureSacrificeActivationPolicy.AimOf(activation, ctx)
                ?? TargetedDamageActivationPolicy.AimOf(activation, ctx);
            return Task.FromResult<PriorityAction>(activation);
        }

        return Task.FromResult(PriorityAction.Pass);
    }

    /// <summary>Maintain the per-turn failed-proposal + fired-ability memos.
    /// Reset on a fresh turn; treat any prior proposal whose card is still
    /// in hand as "dispatcher rejected" so we don't re-offer it.</summary>
    private void UpdateFailureMemos(GameContext ctx)
    {
        if (ctx.TurnNumber != _failedTurnNumber)
        {
            _failedThisTurn.Clear();
            _abilityFiredThisTurn.Clear();
            _failedTurnNumber = ctx.TurnNumber;
            _lastProposed = null;
            _lastAbilityProposed = null;
        }
        if (_lastAbilityProposed is Guid prevAbil)
        {
            _abilityFiredThisTurn.Add(prevAbil);
        }
        _lastAbilityProposed = null;
        if (_lastProposed is Guid prev
            && ctx.Self.Zones.Hand.GetCards().Any(c => c.InstanceId == prev))
        {
            _failedThisTurn.Add(prev);
        }
        _lastProposed = null;
    }

    /// <summary>Pick a legal land, preferring expiring permissions and the visible library top.</summary>
    private PriorityAction? PickLandDrop(GameContext ctx)
    {
        // CR 305.2 — once the land drop is spent (or otherwise unavailable),
        // don't propose ANY land. Without this the bot cycled through every
        // remaining land in hand each turn, each rejected by the loop — a
        // flood of "rejected PlayLand" lines over a long game. LandPlayAvailable
        // is the engine's live LandDropTracker truth (handles extra-drop caps).
        if (!ctx.LandPlayAvailable) return null;
        var permitted = Rules.PlayPermissions.Lands(ctx.Self, ctx.AllPlayers, ctx.ActivePlayer);
        var land = ctx.Self.Zones.Hand.CardsView.Concat(permitted)
            .Where(card => Accepts(card, backFace: false))
            .MinBy(LandPlayPreference.Order);
        var back = Rules.PlayPermissions.Lands(ctx.Self, ctx.AllPlayers, ctx.ActivePlayer, backFace: true)
            .Where(card => Accepts(card, backFace: true)).MinBy(LandPlayPreference.Order);
        if (back is not null && (land is null || LandPlayPreference.Order(back).CompareTo(LandPlayPreference.Order(land)) < 0))
        {
            _lastProposed = back.InstanceId;
            return new PriorityAction.CastSpell(back, [], MdfcBackFace: true);
        }

        if (land == null) return null;
        _lastProposed = land.InstanceId;
        return new PriorityAction.PlayLand(land);

        bool Accepts(ICard card, bool backFace) => !_failedThisTurn.Contains(card.InstanceId)
            && SeatCardView.Of(ctx.Self, card).MayKnowFace && LandPlay.WhyNot(card, ctx, backFace) is null;
    }

    /// <summary>Score every castable spell across hand + graveyard, pick
    /// the highest-priority bid, and return the corresponding CastSpell
    /// action. Returns null when no spell is affordable.</summary>
    private PriorityAction.CastSpell? PickHighestPriorityCast(GameContext ctx, bool sorceryWindow, bool ownCombat = false,
        bool groupTapOnly = false)
    {
        var hand = ctx.Self.Zones.Hand.GetCards();
        var graveyard = ctx.Self.Zones.Graveyard.GetCards();
        // CR 118.9 — cards in EXILE carrying a runtime exile-cast grant
        // (Ragavan / foretell / impulse) are castable from exile via
        // an ExileCastAlternativeCost. Pool only the exile cards whose grant
        // nominates the bot, so the probe surfaces the alt-cost bid.
        var exile = ctx.Self.Zones.Exile.GetCards()
            .Where(c => c is Card concrete
                && ReferenceEquals(concrete.RuntimeExileCastAllowedCaster, ctx.Self));
        var pool = hand.Concat(graveyard).Concat(exile)
            .Where(c => !CurrentCharacteristics.HasType(c, CardType.Land))
            .Where(IsCastableSpell)
            .Where(c => (sorceryWindow || IsInstantSpeed(c))
                && (!groupTapOnly || GroupTapPolicy.HasWorthwhileMode(ctx, c) || AttackProtectionPolicy.HasWorthwhileMode(ctx, c)))
            .Where(c => !ownCombat || c is Card { Definition.HasSplitSpellFaces: true } || IsCombatCast(c, ctx))
            .Where(c => !_failedThisTurn.Contains(c.InstanceId))
            .Where(c => TargetsExist(c, ctx))
            .ToList();

        // CR 601.3e — Mystic Forge / Bolas's Citadel grant "you may cast
        // [artifact / colorless / any] spells from the top of your library".
        // When an active grant makes the top library card a legal cast source,
        // enumerate it as a printed-cost bid using the same machinery as an
        // in-hand spell. Played from the library; SpellCastFlow already moves a
        // card from whatever zone it occupies onto the stack and stamps the
        // "cast from library" sentinel.
        var topCast = Rules.LibraryTopPlayPermissions.CastableSpellFromTop(ctx.Self);
        if (topCast != null
            && SeatCardView.Of(ctx.Self, topCast).MayKnowFace
            && IsCastableSpell(topCast)
            && (!ownCombat || IsCombatCast(topCast, ctx))
            && (!groupTapOnly || GroupTapPolicy.HasWorthwhileMode(ctx, topCast) || AttackProtectionPolicy.HasWorthwhileMode(ctx, topCast))
            && (sorceryWindow || IsInstantSpeed(topCast))
            && !_failedThisTurn.Contains(topCast.InstanceId)
            && TargetsExist(topCast, ctx))
        {
            pool.Add(topCast);
        }

        var bids = new List<(ICard Card, ManaCost Cost, IAlternativeCost? Alt, int Priority)>();
        foreach (var card in pool)
        {
            if (card is not Card { Definition.HasSplitSpellFaces: true })
                CollectCastBidsForCard(ctx, sorceryWindow, card, bids);
        }
        if (pool.Any(card => card is Card { Definition.HasSplitSpellFaces: true }))
        {
            var dry = new OfferDryRun(ctx, ctx.Self.Game?.Services.Effects);
            foreach (var way in CastOptions.Candidates(ctx.Self, ctx))
            {
                if (way.Card is not Card { Definition.HasSplitSpellFaces: true } || !pool.Contains(way.Card)
                    || dry.Offer(way) is null) continue;
                var cast = new PriorityAction.CastSpell(way.Card, [], AlternativeCost: way.Alternative);
                if (!CastJudge.AsAnnounced(ctx, cast, view => (!ownCombat || IsCombatCast(way.Card, view))
                        && (view.SpellDefinitions?.Invoke(way.Card, view.Self) is not { } half
                            || TargetPoolDefaults.HasOpposingStackTarget(half, view)))) continue;
                bids.Add((way.Card, way.ManaCost, way.Alternative, way.ManaCost.CheapestTotal));
            }
        }

        // Of equal bids the card whose permission ends first comes first: the ranking below keeps the order of equals.
        if (bids.Exists(static b => Keywords.ExilePlayPermission.PlayPriority(b.Card) != int.MaxValue))
            bids = [.. bids.OrderBy(static b => Keywords.ExilePlayPermission.PlayPriority(b.Card))];

        // CR 701.21a — nor a cast that sacrifices more than it buys.
        bids.RemoveAll(b => CreatureSacrificeActivationPolicy.NetCast(b.Card, b.Alt, offered: null, ctx) <= 0);

        // The shared judge costs more than the bids, so it is asked from the best one down until one passes.
        var ordered = bids.Exists(static b => CastJudge.PreparesOwnCast(b.Card))
            ? bids.OrderByDescending(static b => CastJudge.PreparesOwnCast(b.Card)).ThenByDescending(static b => b.Priority)
            : bids.OrderByDescending(static b => b.Priority);
        var best = ordered.FirstOrDefault(b => !CastJudge.AsAnnounced(
            ctx, new PriorityAction.CastSpell(b.Card, [], AlternativeCost: b.Alt), view => Holds(view, b.Card, b.Alt)));
        if (best.Card == null) return null;
        best = CastJudge.BeforeGrowthFollowUp(ctx, bids, best, (card, alt) => !CastJudge.AsAnnounced(ctx,
            new PriorityAction.CastSpell(card, [], AlternativeCost: alt), view => Holds(view, card, alt)));
        _lastProposed = best.Card.InstanceId;
        _lastProposedAlternative = best.Alt;
        return new PriorityAction.CastSpell(
            best.Card,
            Array.Empty<object>(),
            AlternativeCost: best.Alt,
            AdditionalCosts: DoubleCountersPolicy.PayableKicker(best.Card, best.Alt, ctx));
    }

    /// <summary>Enumerate printed- and alt-cost bids for a single card,
    /// appending each to <paramref name="bids"/>. Encapsulates the vanilla-
    /// shell penalty, mana-hold reserve, and graveyard-requires-alt-cost
    /// rules so <see cref="PickHighestPriorityCast"/> remains a flat
    /// "iterate + argmax" loop.</summary>
    private void CollectCastBidsForCard(
        GameContext ctx,
        bool sorceryWindow,
        ICard card,
        List<(ICard Card, ManaCost Cost, IAlternativeCost? Alt, int Priority)> bids)
    {
        // Vanilla-shell graceful degrade: notice + apply a -100 penalty so
        // the bot only picks an unimplemented card when no implemented
        // alternative bid wins.
        if (card.IsVanillaShell)
        {
            _vanillaTracker?.Notice(card, ctx.Self, "castable-spell enumeration");
        }
        var vanillaPenalty = card.IsVanillaShell ? -100 : 0;

        // CR 117.7 / 601.2f — bot affordability mirrors the real cast
        // pipeline (includes SpellCostIncreaseAbility riders from each
        // player's battlefield).
        var printedCost = Majik.Core.Costs.CostReduction.TotalCost(card, ctx.Self, ctx.AllPlayers, activePlayer: ctx.ActivePlayer);
        // CR 601.3e — a card the controller may cast from the top of their
        // library (Mystic Forge / Bolas's Citadel) is paid with its printed
        // cost, same as an in-hand spell — so route it through the in-hand bid
        // path even though it is in the Library zone.
        var castableFromTop = card.Zone == ZoneType.Library
            && ReferenceEquals(
                Rules.LibraryTopPlayPermissions.CastableSpellFromTop(ctx.Self), card);
        var inHand = card.Zone == ZoneType.Hand || castableFromTop;

        // CR 118.9 — a top-cast under a grant that REQUIRES an alternative cost
        // (Bolas's Citadel: pay life equal to mana value rather than mana) must
        // be routed with that alt cost INSTEAD of its printed cost. Emit exactly
        // that single bid (no printed-cost bid — the printed mana cost is not a
        // legal payment for a Bolas top-cast).
        if (castableFromTop)
        {
            var mandatoryAlt =
                Rules.LibraryTopPlayPermissions.MandatoryTopCastAltCostFor(ctx.Self, card);
            if (mandatoryAlt != null)
            {
                // CR 601.2f — the alternative cost's total, taxed and reduced
                // like the mana cost (the dispatcher pays this; issue 3779).
                var mandatoryTotal = Majik.Core.Costs.CostReduction.TotalCost(card, ctx.Self, ctx.AllPlayers, mandatoryAlt, activePlayer: ctx.ActivePlayer);
                if (mandatoryAlt.CanCastFor(card, ctx.Self)
                    && TryPickManaSources(ctx.Self, mandatoryTotal, Majik.Core.Mana.ManaSpendContext.ForProspectiveCast(card, ctx.Self)) != null)
                {
                    bids.Add((card, mandatoryTotal, mandatoryAlt,
                        printedCost.TotalValue + vanillaPenalty));
                }
                return;
            }
        }

        var altBids = EnumerateAlternativeCostBids(ctx, card);

        if (inHand)
        {
            AppendInHandBids(ctx, sorceryWindow, card, printedCost, altBids, vanillaPenalty, bids);
        }
        else
        {
            // Graveyard / off-hand zone — alt cost is the ONLY legal path.
            var cheapestAlt = altBids
                .OrderBy(b => b.Cost.TotalValue)
                .Cast<(ManaCost Cost, IAlternativeCost Alt)?>()
                .FirstOrDefault();
            if (cheapestAlt is { } chosen)
            {
                bids.Add((card, chosen.Cost, chosen.Alt, printedCost.TotalValue + vanillaPenalty));
            }
        }
    }

    /// <summary>Walk the alt-cost probe for a card, filtering to those that
    /// pass CanCastFor and whose mana cost is actually payable by the
    /// current pool.</summary>
    private List<(ManaCost Cost, IAlternativeCost Alt)> EnumerateAlternativeCostBids(
        GameContext ctx, ICard card)
    {
        var altBids = new List<(ManaCost Cost, IAlternativeCost Alt)>();
        var probe = Keywords.ExilePlayPermission.PlayPriority(card) != int.MaxValue ? TimedExileCastProbe : _altCostProbe;
        var candidates = probe?.CandidatesFor(card, ctx.Self, ctx) ?? [];
        // CR 702.34a — a printed flashback is itself a cast way; optional probes offer granted ways.
        // The dry run also asks for its costs beside mana (three creatures to sacrifice).
        if (card.Zone == ZoneType.Graveyard && PrintedCastCosts.Flashback(card) is not null)
        {
            var dry = new OfferDryRun(ctx, ctx.Self.Game?.Services.Effects);
            candidates = candidates.Concat(CastOptions.FromGraveyard(card, ctx.Self, ctx)
                .Where(way => way.Id == CastOptions.FlashbackId && dry.Offer(way) is not null).Select(way => way.Alternative!));
        }
        foreach (var alt in candidates)
        {
            if (!alt.CanCastFor(card, ctx.Self)) continue;
            // CR 601.2f — the total the dispatcher pays (issue 3779).
            var total = Majik.Core.Costs.CostReduction.TotalCost(card, ctx.Self, ctx.AllPlayers, alt, activePlayer: ctx.ActivePlayer);
            if (TryPickManaSources(ctx.Self, total, Majik.Core.Mana.ManaSpendContext.ForProspectiveCast(card, ctx.Self)) == null) continue;
            altBids.Add((total, alt));
        }
        return altBids;
    }

    /// <summary>Append in-hand bids for a single card: printed-cost bid
    /// (affordable + sequencing bonus + mana-hold reserve), and the
    /// cheapest strictly-cheaper alt-cost bid. Bid priority uses the
    /// printed cost so a $1 alt on {2}{R} still ranks as a {2}{R} bid.
    /// </summary>
    private void AppendInHandBids(
        GameContext ctx,
        bool sorceryWindow,
        ICard card,
        ManaCost printedCost,
        List<(ManaCost Cost, IAlternativeCost Alt)> altBids,
        int vanillaPenalty,
        List<(ICard Card, ManaCost Cost, IAlternativeCost? Alt, int Priority)> bids)
    {
        // Mana-hold reserve: during sorcery windows, hold back the cheapest
        // reactive instant's worth of mana when opp has potential threats.
        // Skipped when this bid IS the reactive card (we're casting it).
        var reserve = sorceryWindow && !IsInstantSpeed(card)
            ? ManaHoldReserve(ctx) : 0;
        var futureValue = CastJudge.ReboundValue(ctx, card) + CastJudge.ExtraLandfallFirings(ctx, card)
            + CastJudge.ExtraCombatDamageRecipients(ctx, card);
        if (CanAffordWithReserve(ctx.Self, printedCost, reserve, Majik.Core.Mana.ManaSpendContext.ForProspectiveCast(card, ctx.Self)))
        {
            var intent = _cardRepository?.IntentFor(card.Name) ?? BotIntent.None;
            bids.Add((card, printedCost, null, printedCost.TotalValue
                + SequencingBonus(card, ctx, sorceryWindow, intent)
                + futureValue
                + vanillaPenalty));
        }
        // Alt-cost bids: cheapest alt strictly cheaper than printed cost
        // (alts usually have a downside — pitch a card, etc.).
        var cheapestAlt = altBids
            .Where(b => b.Cost.TotalValue < printedCost.TotalValue)
            .OrderBy(b => b.Cost.TotalValue)
            .Cast<(ManaCost Cost, IAlternativeCost Alt)?>()
            .FirstOrDefault();
        if (cheapestAlt is { } chosen)
        {
            bids.Add((card, chosen.Cost, chosen.Alt, printedCost.TotalValue + futureValue + vanillaPenalty));
        }
    }

    /// <summary>Mana to reserve for reactive instants during a sorcery
    /// window. Returns the cheapest instant's CMC when we have one in hand
    /// AND opp has an untapped creature that could attack next turn. Zero
    /// otherwise — when opp has no offense or we have no responsive cards
    /// to hold up, all mana is free for sorcery-speed play.</summary>
    /// <summary>Test-only entry point. Use the public priority loop in
    /// production — direct invocation is only needed to assert intent-aware
    /// hold logic in isolation.</summary>
    internal int ManaHoldReserveForTests(GameContext ctx) => ManaHoldReserve(ctx);

    private int ManaHoldReserve(GameContext ctx)
    {
        // Reactive intent classes — instants worth holding mana for during
        // a sorcery window. Cantrip / Draw / Ramp instants don't need a
        // reservation (we'd rather spend the mana now).
        const BotIntent reactiveMask =
            BotIntent.Burn | BotIntent.Removal | BotIntent.Counter
            | BotIntent.CombatTrick | BotIntent.Protection | BotIntent.Bounce;

        var instants = ctx.Self.Zones.Hand.GetCards()
            .Where(c => CurrentCharacteristics.HasType(c, CardType.Instant))
            .Where(c => !_failedThisTurn.Contains(c.InstanceId))
            .Where(c =>
                _cardRepository == null
                || _cardRepository.IntentFor(c.Name).HasAny(reactiveMask))
            .OrderBy(c => Majik.Core.ValueObjects.ManaCost.Parse(c.ManaCost ?? "").TotalValue)
            .ToList();
        if (instants.Count == 0) return 0;

        var oppHasOffense = OpponentThreat.Others(ctx, ctx.Self)
            .Any(o => o.Zones.Battlefield.GetCards().Creatures().Any(c => !c.IsTapped));
        if (!oppHasOffense) return 0;

        return Majik.Core.ValueObjects.ManaCost.Parse(instants[0].ManaCost ?? "").TotalValue;
    }

    /// <summary>True iff the supplied cost can be paid AND we'd still have
    /// <paramref name="reserve"/> untapped sources left over. Reserve is
    /// generic-only for the simple model (refinements can extend to
    /// color-specific reserves).</summary>
    private static bool CanAffordWithReserve(Player self, Majik.Core.ValueObjects.ManaCost cost, int reserve, Majik.Core.Mana.ManaSpendContext spend)
    {
        if (reserve <= 0) return TryPickManaSources(self, cost, spend) != null;
        var untapped = self.Zones.Battlefield.GetCards()
            .OfType<Permanent>()
            .Where(p => !p.IsTapped)
            // CR 305.6 / 305.7 — the land's effective mana abilities, from the
            // game's layer service, exactly as the payment reads them: under
            // Blood Moon a Steam Vents makes only {R}.
            .Where(p => HasActivatableManaAbility(p, spend))
            .Count();
        if (untapped < cost.CheapestTotal + reserve) return false;
        return TryPickManaSources(self, cost, spend) != null;
    }

    /// <summary>Sequencing bonus to break CMC ties:
    /// + Creatures get +3 when our battlefield has &lt; 2 creatures (build
    ///   board before doing other things).
    /// + Instants get -1 during sorcery windows (save for opp's turn —
    ///   the instant-window cast path can fire them reactively).
    /// + Sorceries get +1 during sorcery windows (use-it-or-lose-it; we
    ///   can't cast them later this turn).
    /// Net effect: highest-CMC affordable still wins most ties; the
    /// bonuses kick in for same-CMC pairs.</summary>
    /// <summary>Test-only entry point. Production callers go through the
    /// priority bid loop; this surface exists so intent-bias rules can be
    /// asserted in isolation.</summary>
    internal static int SequencingBonusForTests(ICard card, GameContext ctx, bool sorceryWindow, BotIntent intent)
        => SequencingBonus(card, ctx, sorceryWindow, intent);

    private static int SequencingBonus(ICard card, GameContext ctx, bool sorceryWindow, BotIntent intent)
    {
        var bonus = CastJudge.SharedKeywordValue(card, ctx.Self);
        var ourCreatures = ctx.Self.Zones.Battlefield.GetCards()
            .Creatures().Count();
        var ourLands = ctx.Self.Zones.Battlefield.GetCards()
            .Count(c => CurrentCharacteristics.HasType(c, CardType.Land));
        var oppHasFinisher = OpponentThreat.Others(ctx, ctx.Self)
            .Any(o => o.Zones.Battlefield.GetCards().Creatures().Any(c => c.CombatDamagePower() >= 5));

        if (CurrentCharacteristics.HasType(card, CardType.Creature) && ourCreatures < 2) bonus += 3;
        if (sorceryWindow)
        {
            if (CurrentCharacteristics.HasType(card, CardType.Sorcery)) bonus += 1;
            if (CurrentCharacteristics.HasType(card, CardType.Instant)) bonus -= 1;
        }

        // Intent bias. No-ops when intent is None — legacy bonus shape preserved
        // for unannotated / pre-classifier cards.
        if (intent.HasAny(BotIntent.Ramp) && ourLands < 4) bonus += 4;
        if (intent.HasAny(BotIntent.Removal) && oppHasFinisher) bonus += 5;
        if (intent.HasAny(BotIntent.Heal) && ctx.Self.LifeTotal <= 8) bonus += 4;
        if (intent.HasAny(BotIntent.Wrath) && ourCreatures == 0) bonus -= 10;

        return bonus;
    }

    private readonly StationRepeat _station = new();

    private IActivatedAbility? PickNextCastCopy(GameContext ctx)
    {
        if (ctx.Self.Zones.Hand.Count == 0) return null;
        var cards = ctx.Self.Zones.Battlefield.CardsView;
        for (var cardIndex = 0; cardIndex < cards.Count; cardIndex++)
        {
            if (cards[cardIndex] is not Permanent permanent) continue;
            var abilities = permanent.EffectiveAbilities;
            for (var abilityIndex = 0; abilityIndex < abilities.Count; abilityIndex++)
                if (abilities[abilityIndex] is IActivatedAbility ability && SpellCopyPolicy.IsNextCastCopyActivation(ability)
                    && !_abilityFiredThisTurn.Contains(ability.Id) && CastJudge.WorthActivatingNextCastCopy(ability, ctx))
                    return ability;
        }
        return null;
    }

    private IActivatedAbility? PickActivatedAbility(GameContext ctx, bool groupTapOnly = false)
    {
        var self = ctx.Self;
        var abilities = self.Zones.Battlefield.GetCards()
            .SelectMany(c => c.Abilities.OfType<IActivatedAbility>())
            // Mana abilities are excluded — they don't fire as priority
            // actions; the mana-payment path consumes them.
            .Where(a => a is not IManaAbility && !SpellCopyPolicy.IsNextCastCopyActivation(a));
        if (groupTapOnly)
            abilities = abilities.Where(static a => a is ActivatedAbility { Definition: Definitions.ActivatedAbilityDef frame }
                && GroupTapPolicy.IsGroup(frame.Effect));
        var candidates = abilities
            // Once a turn, but a sacrifice that wins is repeated until it has, and station while it is paid.
            .Where(a => !_abilityFiredThisTurn.Contains(a.Id)
                || _station.Allows(a, self)
                || CreatureSacrificeActivationPolicy.Wins(a, self, ctx.AllPlayers))
            // Judge library activations from public information and keep the reveal source for combat.
            .Where(a => LibraryActivationPolicy.WorthActivating(a, self)
                && RevealDamageActivationPolicy.Worth(a, ctx) is not false
                && DrawThenHandEntryActivationPolicy.Worth(a, ctx) is not false
                && LinkedGraveyardExilePolicy.Worth(a, ctx) is not false
                && ExiledCastActivationPolicy.Worth(a, ctx) is not false
                && TreasureExileActivationPolicy.Worth(a, ctx) is not false)
            // The same creature cannot both make the mana and pay the counted tap (CR 601.2g-h).
            .Where(a => TapCostPolicy.HasCountedTap(a) || GraveyardReturnPolicy.Judges(a)
                ? new Game.Offering.OfferDryRun(ctx, self.Game?.Services.Effects).WhyNotActivate(a) is null
                    && TapCostPolicy.WorthActivating(a, ctx)
                : a.Costs.All(cost => cost.CanPay(self)))
            // CR 602.2b — an ability whose required targets don't exist
            // can't be activated.
            .Where(a => a is not Majik.Core.Abilities.ActivatedAbility withTargets
                || Targeting.TargetFeasibility.HasLegalTargets(withTargets.TargetRequests, ctx, withTargets.Source))
            // #3699 — not when the only target left is a permanent its own
            // cost sacrifices (Ghost Quarter aimed at itself, CR 608.2b).
            .Where(a => a is not Majik.Core.Abilities.ActivatedAbility sacrificing
                || TargetPoolDefaults.HasTargetSurvivingCosts(sacrificing, ctx))
            // Not an activation that would change nothing now (crewing a
            // Vehicle that is already a creature).
            .Where(a => a is not Majik.Core.Abilities.ActivatedAbility idle || idle.WouldChangeAnythingNow(ctx))
            // Nor a return to hand that could only take back its own permanents for nothing.
            .Where(a => a is not Majik.Core.Abilities.ActivatedAbility returning
                || ReturnToHandActivationPolicy.WorthActivating(returning, self, ctx)
                    && PhaseOutPolicy.WorthActivating(returning, ctx))
            // Nor one whose other costs take what the bot would rather keep.
            .Where(a => ObjectCostActivationPolicy.WorthActivating(a, self, ctx))
            // CR 701.21a — not a sacrifice that buys less than it gives up.
            .Where(a => CreatureSacrificeActivationPolicy.WorthActivating(a, self, ctx.AllPlayers) != false)
            // A change that ends at cleanup: only when it matters now, and nothing kept is paid for it.
            .Where(a => TurnChangePolicy.WorthActivating(a, ctx))
            .Where(a => AnnouncedTokenPolicy.WorthActivating(ctx, a))
            // Nor one that throws away a hand better than what it draws.
            .Where(a => HandRedrawPolicy.WorthActivating(a, ctx))
            // Nor a copy until cleanup that would not fight better.
            .Where(a => CopyActivationPolicy.WorthActivating(a, ctx))
            // A group destroyed or exiled: not at more cost to the bot than to its opponents.
            .Where(a => GroupRemovalPolicy.WorthActivating(a, ctx))
            // Nor a removal that could only take the bot's own.
            .Where(a => TargetedRemovalActivationPolicy.WorthActivating(a, ctx))
            // CR 704.5a — nor one whose effect takes the last life.
            .Where(a => !LifeLossRule.Refuses(ctx, self, new PriorityAction.ActivateAbility(a, [])))
            // Nor damage that could only hit the bot's own, or a source sacrificed for nothing.
            .Where(a => TargetedDamageActivationPolicy.WorthActivating(a, ctx))
            .Where(a => GraveyardReturnPolicy.Gain(a, ctx) is not <= 0)
            // Nor a harm that must have more targets than opponents have to lose.
            .Where(a => RequiredTargetsPolicy.WorthActivating(a, ctx))
            .ToList();
        // Prefer abilities whose TargetRequests resolve cleanly (we have
        // an opponent / creature / etc. to point at). Simple "first
        // affordable" works at v1; better scoring (Walking Ballista
        // damage first, draw second, etc.) is future work.
        return candidates.FirstOrDefault(a => CreatureSacrificeActivationPolicy.Wins(a, self, ctx.AllPlayers))
            ?? candidates.FirstOrDefault();
    }

    /// <summary>
    /// CR 601.2c — a spell can be cast only if its required targets exist (a
    /// modal spell: enough modes have them). Uses the engine's own spell
    /// definition and feasibility check — the one the client's legal-action
    /// list uses — so the bot stops starting casts the engine can only
    /// rewind. With no definition resolver on the context every spell passes.
    /// An instant or sorcery the dispatcher has no definition for is not
    /// proposed (CR 608.2: casting it would do nothing).
    /// </summary>
    private static bool TargetsExist(ICard card, GameContext ctx)
    {
        if (SpellSupport.CannotBeCast(card, ctx.Self, ctx.SpellDefinitions)) return false;
        if (!EntryReturnPolicy.WorthCasting(card, ctx.Self, ctx)) return false;
        // #4156 — the game refuses a card the engine does not implement.
        if (ctx.RefusesUnimplementedCards
            && !Majik.Core.CardData.CardImplementation.IsFacePlayable(card, backFace: false, out _)) return false;
        // The dry run checks each half; the availability of the left target says nothing about the right.
        if (card is Card { Definition.HasSplitSpellFaces: true }) return true;
        return ctx.SpellDefinitions?.Invoke(card, ctx.Self) is not { } definition
            || (Targeting.TargetFeasibility.HasLegalTargets(definition, ctx, card)
                && TargetPoolDefaults.HasOpposingStackTarget(definition, ctx));
    }

    private static bool IsCombatCast(ICard card, GameContext game) =>
        TurnChangePolicy.IsForCombat(card, game) || PhaseOutPolicy.ProtectsInCombat(game, card);

    private static bool IsCastableSpell(ICard c) =>
        CurrentCharacteristics.HasType(c, CardType.Creature)
        || CurrentCharacteristics.HasType(c, CardType.Artifact)
        || CurrentCharacteristics.HasType(c, CardType.Enchantment)
        || CurrentCharacteristics.HasType(c, CardType.Planeswalker)
        || CurrentCharacteristics.HasType(c, CardType.Battle)
        || CurrentCharacteristics.HasType(c, CardType.Instant)
        || CurrentCharacteristics.HasType(c, CardType.Sorcery);

    /// <summary>Castable at instant speed: Instants, or permanents with the
    /// Flash keyword (CR 702.8). Sorcery-speed cards (sorceries, vanilla
    /// creatures, etc.) are filtered out during instant windows.</summary>
    private static bool IsInstantSpeed(ICard c)
    {
        if (CurrentCharacteristics.HasType(c, CardType.Instant)) return true;
        return c.Abilities.OfType<KeywordAbility>().Any(k =>
            string.Equals(k.Keyword, "Flash", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True when we have something to react to — opponent's combat
    /// phases (attackers/blockers windows), a non-empty stack (a spell or
    /// ability we might want to counter / piggy-back on), or opponent's
    /// end step (Brainstorm window). Conservative: outside these phases
    /// the bot still passes to avoid wasting mana on speculative casts.</summary>
    private static bool IsReactiveWindow(GameContext ctx)
    {
        if (!ctx.Stack.IsEmpty) return true;
        // Opponent's turn — react during combat or end step.
        if (!ReferenceEquals(ctx.Self, ctx.ActivePlayer))
        {
            var p = ctx.CurrentPhase;
            return p == Majik.Core.StateMachine.StepStateType.DeclareAttackers
                || p == Majik.Core.StateMachine.StepStateType.DeclareBlockers
                || p == Majik.Core.StateMachine.StepStateType.CombatDamage
                || p == Majik.Core.StateMachine.StepStateType.End;
        }
        return false;
    }

    /// <summary>
    /// CR 605.3a / 302.6 — the mana abilities of <paramref name="p"/> that can
    /// be activated now, read through the layers (CR 305.7). A summoning-sick
    /// creature (Dryad Arbor, Delighted Halfling), Springleaf Drum with no
    /// untapped creature, or Mox Opal without metalcraft makes no mana, so the
    /// pick and the affordability check must not count it; the engine's
    /// payment rejects it (#3673).
    /// </summary>
    private static IEnumerable<IManaAbility> ActivatableManaAbilities(Permanent p, Majik.Core.Mana.ManaSpendContext spend)
    {
        if ((p.Controller ?? p.Owner) is not { } payer) return [];
        return new Majik.Core.Payments.ManaAvailability(Majik.Core.Payments.PaymentContext.For(payer))
            .ImmediateAbilities(p).Where(a => spend.Permits(a.SpendRestriction) && !ManaAbility.TapsForNothing(a));
    }

    private static bool HasActivatableManaAbility(Permanent p, Majik.Core.Mana.ManaSpendContext spend) => ActivatableManaAbilities(p, spend).Any();
    private static List<ICard>? TryPickManaSources(Player self, ManaCost cost, Majik.Core.Mana.ManaSpendContext spend)
    {
        // CR 107.4e (#3718) — a hybrid pip is paid by one of its halves: the
        // cost is affordable when one of its plain resolutions is.
        foreach (var plain in cost.HybridResolutions())
        {
            if (TryPickPlainManaSources(self, plain, spend) is { } picked) return picked;
        }
        return null;
    }

    private static List<ICard>? TryPickPlainManaSources(Player self, ManaCost cost, Majik.Core.Mana.ManaSpendContext spend)
    {
        // CR 305.6 — same null-layers fallback as CanAffordWithReserve.
        // When the bot is wired with a ContinuousEffectsService accessor
        // in the future, switch from null to the real service here so
        // Blood-Moon-retyped lands are picked by their NEW mana profile.
        var pool = self.Zones.Battlefield.GetCards()
            .OfType<Permanent>()
            .Where(p => !p.IsTapped)
            .Where(p => HasActivatableManaAbility(p, spend))
            .ToList();

        // One activation may supply several pips, but it still spends the source once (CR 106.1, 605.3a).
        // Ask the payment search when one source can make more than one mana. The single-pip
        // estimate below cannot compare a counted output with the other abilities on that source.
        if (cost.CheapestTotal > 1 && cost.PhyrexianPips.Count == 0
            && pool.Any(p => ActivatableManaAbilities(p, spend).Any(a => a.ManaGenerated.CheapestTotal > 1)))
        {
            var resolver = Majik.Core.Payments.PaymentContext.For(self).Search;
            if (resolver.TryAutoSelectSources(self, cost, out var payment, exclude: null, spend))
                return payment.Sources.Distinct().ToList();
        }

        var picked = new List<ICard>();
        var used = new HashSet<Permanent>();

        // Any of the source's activatable abilities may pay the pip: a dual
        // land's second colour is its second ability, not its first.
        bool Produces(Permanent p, Func<ManaCost, int> selector)
            => ActivatableManaAbilities(p, spend).Any(a => selector(a.ManaGenerated) > 0);

        // CR 107.4h — with {S} to pay, snow sources are kept for it.
        var forPips = cost.Snow == 0 ? pool : pool.OrderBy(p => Majik.Core.Mana.ManaUnit.IsSnowSource(p)).ToList();

        var quotas = new (Func<ManaCost, int> selector, int needed)[]
        {
            (m => m.White, cost.White),
            (m => m.Blue,  cost.Blue),
            (m => m.Black, cost.Black),
            (m => m.Red,   cost.Red),
            (m => m.Green, cost.Green),
            // CR 106.1b / 601.2g — a {C} pip takes colorless mana only.
            // {C} pips are a tagged subset of Generic, so the generic loop
            // below covers only the rest.
            (m => m.Colorless, cost.Colorless),
        };

        foreach (var (selector, needed) in quotas)
        {
            for (var i = 0; i < needed; i++)
            {
                var src = forPips.FirstOrDefault(p => !used.Contains(p) && Produces(p, selector));
                if (src == null) return null;
                used.Add(src);
                picked.Add(src);
            }
        }
        for (var i = 0; i < cost.Snow; i++)
        {
            var src = pool.FirstOrDefault(p => !used.Contains(p) && Majik.Core.Mana.ManaUnit.IsSnowSource(p));
            if (src == null) return null;
            used.Add(src);
            picked.Add(src);
        }
        for (var i = 0; i < cost.PlainGeneric; i++)
        {
            var src = forPips.FirstOrDefault(p => !used.Contains(p));
            if (src == null) return null;
            used.Add(src);
            picked.Add(src);
        }
        return picked;
    }

    public Task<MulliganDecision> ChooseMulliganAsync(GameContext ctx, IReadOnlyList<ICard> hand, int mulligansTaken, CancellationToken ct = default)
    {
        // Keep hands with 2–5 lands (CR 103.4 mulligan policy — most
        // 60-card decks want 2–4 lands in their opening seven). Below
        // 2 = mana-screwed; above 5 = mana-flooded. Always keep after
        // 3 mulligans to avoid digging into a one-card hand.
        var landCount = hand.Count(c => CurrentCharacteristics.HasType(c, CardType.Land));
        var keep = mulligansTaken >= 3 || (landCount >= 2 && landCount <= 5);
        return Task.FromResult(keep ? MulliganDecision.Keep : MulliganDecision.Mulligan);
    }

    public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext ctx, TargetRequest request, CancellationToken ct = default)
    {
        request = WardPricePolicy.Constrain(ctx, ExiledCastActivationPolicy.Constrain(AimedByXPolicy.Constrain(ctx,
            TargetPoolDefaults.WithoutSacrificed(request, _sacrificedByActivation))));
        if (request.CountIsX && request.LegalCandidates.Count < request.MinTargets)
            return Task.FromResult<IReadOnlyList<object>>([]);
        if (GoadTargetPolicy.Pick(ctx, ctx.Self, request) is { } goaded) return Task.FromResult(goaded);
        if (TokenCopyPolicy.Pick(ctx, request) is { } copies) return Task.FromResult(copies);
        if (request.Effect is Definitions.EffectDef.TokensForExiledCreatures
            && TargetEffect.OfRequest(ctx, ctx.Self, request) is { ExchangeToken: not null } exchange)
            return Task.FromResult<IReadOnlyList<object>>(request.LegalCandidates
                .OrderByDescending(candidate => exchange.ExchangeWorth(candidate, ctx.Self)).Take(request.MinTargets).ToArray());
        if (SpellCopyPolicy.Choose(ctx, request) is { } spell) return Task.FromResult(spell);
        if (AttackRewardPolicy.HostForEquip(ctx, request) is { } attacker)
            return Task.FromResult<IReadOnlyList<object>>([attacker]);
        if (DividedDamagePolicy.Pick(ctx.Self, request) is { } recipients) return Task.FromResult(recipients);
        if (CreatureSacrificeActivationPolicy.TryAim(request, _aim, out var aimed))
        {
            _aim = null;
            return Task.FromResult(aimed);
        }
        if (NamedCounterTargetPolicy.Pick(ctx.Self, request) is { } marker) return Task.FromResult(marker);
        // CR 508.7: whose attack to move, the policy shared by both bots.
        if (AttackReselectionPolicy.TryAim(ctx, request, out var moved))
            return Task.FromResult(moved);
        if (RequiredTargetsPolicy.ChooseForOpponent(ctx, request) is { } bySeat) return Task.FromResult(bySeat);
        if (FightPolicy.Pick(ctx.Self, request) is { } fighters) return Task.FromResult(fighters);
        if (CastJudge.ChooseSecondRemovalTarget(ctx, request) is { } second) return Task.FromResult(second);
        if (GraveyardExileTargetPolicy.Pick(ctx.Self, request) is { } graveyard) return Task.FromResult(graveyard);
        if (OptionalOtherPermanentTargetPolicy.Pick(ctx, request) is { } optionalOther) return Task.FromResult(optionalOther);
        if (ShuffleTargetPolicy.Pick(ctx, ctx.Self, request) is { } shuffler) return Task.FromResult(shuffler);
        if (HandRedrawPolicy.Pick(ctx, request) is { } counted) return Task.FromResult(counted);
        if (request.CopyRetarget is { } retarget)
        {
            var foe = OpponentThreat.Top(ctx, ctx.Self);
            return Task.FromResult(SpellCopyPolicy.Retarget(ctx, ctx.Self, request, retarget,
                (target, effect) => AimedByXPolicy.Worthwhile(target, request, effect, request.Effect, ctx)
                    ? Score(target, ctx.Self, foe, effect.Polarity == TargetPolarity.Beneficial,
                        request.Description, request.Intent)
                    : 0, out _));
        }
        if (request.Effect is { } borrowing && borrowing.DescribeBorrowedTarget() == request.RequirementIndex)
            return Task.FromResult<IReadOnlyList<object>>(request.LegalCandidates
                .OrderByDescending(candidate => BorrowedCreaturePolicy.Worth(candidate, ctx.Self, borrowing)).Take(request.MinTargets).ToArray());
        var label = (request.Description ?? "").ToLowerInvariant();
        var opponent = OpponentThreat.Top(ctx, ctx.Self);
        // Prefer self-side targets when the request's BotIntent flags a
        // self-favoring effect (Buff/Heal/Protection/Draw/Cantrip). Fall back
        // to the legacy label-sniff when no intent was stamped (e.g. older
        // templates or compiled rows from pre-classifier DBs).
        var preferSelf = request.Intent.HasAny(
                             BotIntent.Buff | BotIntent.Heal
                             | BotIntent.Protection | BotIntent.Draw
                             | BotIntent.Cantrip | BotIntent.BenefitsTarget)
                         || (request.Intent == BotIntent.None && LabelIsBuff(label));

        // CR 601.2c: a spell may harm one target and help its caster or another target beside it. What the instruction does
        // to this slot decides its side, not what the whole spell is for.
        var (instruction, slot) = TargetEffect.InstructionOf(request.Effect ?? EffectBeingCast(ctx), request, request.RequirementIndex);
        if (instruction is Definitions.EffectDef.Sequence
            && TargetEffect.OfSlot(instruction, slot) is { Polarity: not TargetPolarity.Unknown } said)
            preferSelf = said.Polarity == TargetPolarity.Beneficial;

        // CR 303.4a: an Aura helps or harms what it will enchant, read as both bots read it.
        if (ctx.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, ctx.Self))?.Card is { } aura
            && CurrentCharacteristics.HasType(aura, CardType.Enchantment) && CurrentCharacteristics.HasSubtype(aura, CardSubtype.Aura))
        {
            var polarity = TargetEffect.OfSpell(aura, request, request.RequirementIndex, request.RequirementCount).Polarity;
            preferSelf = request.Description is "target player" or "target opponent"
                ? polarity == TargetPolarity.Beneficial : polarity != TargetPolarity.Harmful;
        }

        if (AttackRewardPolicy.HostForCast(ctx, ctx.Self, request) is { } curseHost)
            return Task.FromResult<IReadOnlyList<object>>([curseHost]);

        // Engine-supplied candidate list takes precedence. Rank them so the
        // "first N" pick is actually the most-impactful N, not the first N
        // by insertion order. Buff-style effects (label hints like "you
        // control", "you may", or no-opponent-context) flip the ranking to
        // prefer caster-side targets.
        if (request.LegalCandidates.Count > 0 && !request.CandidatesSynthesized)
        {
            // Vanilla-shell graceful degrade: notice any unimplemented card
            // in the candidate pool so the operator hears about it. We still
            // rank + pick normally — for permanents the body / mana value
            // is enough signal even when the printed rules text is opaque.
            if (_vanillaTracker is not null)
            {
                foreach (var candidate in request.LegalCandidates)
                {
                    if (candidate is ICard c && c.IsVanillaShell)
                    {
                        _vanillaTracker.Notice(c, ctx.Self, "target candidate");
                    }
                }
            }
            if (GraveyardReturnPolicy.ForTarget(request) is { } back)
                return Task.FromResult<IReadOnlyList<object>>(request.LegalCandidates
                    .Select(c => (Card: c, Value: GraveyardReturnPolicy.Value(back, c, ctx.Self)))
                    .OrderByDescending(c => c.Value).Take(request.MaxTargets)
                    .Where((c, i) => i < request.MinTargets || c.Value > 0).Select(c => c.Card).ToList());
            var ordered = RankCandidates(request.LegalCandidates, ctx, opponent, preferSelf, label, request.Intent, request.Effect, request);
            return Task.FromResult<IReadOnlyList<object>>(SourceBoundExileTargetPolicy.TakeOptionalOpponents(ctx, request, ordered)
                ?? SeveralTargets(ordered, request, ctx) ?? ordered.Take(request.MinTargets).ToList());
        }

        // Empty candidate list — fall back to engine-side picks. Card
        // binders that lack a candidate-gathering pass (e.g. damage-any
        // templates) get sensible defaults so the cast doesn't crash.
        var picked = new List<object>();
        for (var i = 0; i < request.MinTargets; i++)
        {
            object? choice = label switch
            {
                _ when label.Contains("player") || label.Contains("any target")
                    => PickPlayerTarget(ctx, opponent, preferSelf),
                _ when label.Contains("creature")
                    => PickCreatureTarget(ctx, preferSelf),
                _ when label.Contains("permanent")
                    => PickPermanentTarget(ctx, preferSelf),
                _ when label.Contains("spell")
                    => ctx.Stack.Top,
                _ => opponent,
            };
            // #3667 — only a legal target: the top of the stack is not a
            // spell when it is an ability, and a "mana value 2" rider is not
            // in the label sniff.
            choice = TargetPoolDefaults.WithinPool(choice, request, picked, ctx.Self);
            if (choice != null) picked.Add(choice);
        }
        return Task.FromResult<IReadOnlyList<object>>(picked);
    }

    // ----- target-selection helpers -----

    /// <summary>
    /// The picks of a slot of several permanents whose effect says whether it helps (CR 601.2c): every one of the bot's own
    /// for a help, every opponent's that the change does something to for a harm, then only what the minimum forces. Null for
    /// any other request. One pass over the ranked candidates: no subset is searched.
    /// </summary>
    private static IReadOnlyList<object>? SeveralTargets(IEnumerable<object> ordered, TargetRequest request, GameContext ctx)
    {
        var self = ctx.Self;
        if (request.MaxTargets < (request.HasBoundCeiling ? 1 : 2)
            || (request.Effect ?? EffectBeingCast(ctx)) is not { } effect) return null;
        // A change until end of turn is read from its numbers, one with keywords and numbers among them; a trade of
        // toughness for power is neither a help nor a harm and is left to the ranking.
        var turn = CardText.Families.TurnChangeRows.Of(effect);
        if (turn is { Power: > 0, Toughness: < 0 }) return null;
        var change = RequiredTargetsPolicy.ChangeTo(effect, request.RequirementIndex);
        if ((turn is null ? change?.Helps : turn.Toughness >= 0 && turn.Power >= 0) is not { } helps) return null;
        var ranked = ordered.ToList();
        var wanted = ranked.Where(c => c is Permanent p && (helps
                ? p.Controller == self
                : p.Controller != self && self.Game?.AreOpponents(self.Id, p.Controller!.Id) != false)
                && (change is not { } does || RequiredTargetsPolicy.Touches(does, p)))
            .Take(request.MaxTargets).ToList();
        if (wanted.Count < request.MinTargets)
            // A harm fills its count with other players' first, then with what it does nothing to (a tapped one for "tap").
            wanted.AddRange(ranked.Except(wanted)
                .OrderBy(c => helps || c is not Permanent { Controller: { } controller } p || controller != self ? 0
                    : change is { } harm && !RequiredTargetsPolicy.Touches(harm, p) ? 1 : 2)
                .Take(request.MinTargets - wanted.Count));
        return wanted;
    }

    // A spell's request carries no effect: its definition does. A mode's targets are the mode's own (CR 700.2c).
    private static Definitions.EffectDef? EffectBeingCast(GameContext ctx) =>
        ctx.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, ctx.Self)) is { } cast
            && ctx.SpellDefinitions?.Invoke(cast.Card, ctx.Self)?.AsAnnounced(cast.Additional) is { Modes.Count: 0 } definition
            ? definition.Effect : null;

    /// <summary>Heuristic: rank candidates so high-impact picks come first.
    /// Removal/burn defaults to opponent's biggest threat. Buff defaults to
    /// caster's best attacker. Players: lethal-face when opponent low, else
    /// damage opponent.</summary>
    private static IEnumerable<object> RankCandidates(
        IReadOnlyList<object> candidates, GameContext ctx, Player? opponent,
        bool preferSelf, string label, BotIntent intent = BotIntent.None, Definitions.EffectDef? effect = null,
        TargetRequest? request = null)
    {
        var self = ctx.Self;
        var weights = new Lazy<IReadOnlyDictionary<Player, double>>(() => OpponentThreat.Weights(ctx, self));
        return candidates.OrderByDescending(c =>
        {
            if (TurnChangePolicy.WorthOfATrade(effect, c, self) is { } trade) return trade;
            if (CopyActivationPolicy.WorthOfACopy(effect, c, ctx) is { } copy) return copy;
            double score = Score(c, self, opponent, preferSelf, label, intent);
            if (TurnChangePolicy.WeakensAnEnemyInCombat(effect, c, self)) return score + 1000;
            if (request is not null && TurnChangePolicy.ServesNow(request, c, ctx)) return score + 1000;
            return preferSelf && score < 0 && OpponentThreat.LentToAnAttack(ctx, self, c, weights) is { } lent ? lent : score;
        });
    }

    private static int Score(object candidate, Player self, Player? opponent, bool preferSelf, string label, BotIntent intent = BotIntent.None)
    {
        switch (candidate)
        {
            case Player p:
                if (preferSelf)
                {
                    // Self-favoring effect (Heal, Draw-to-target-player, etc.) —
                    // self beats opponent regardless of life total.
                    return ReferenceEquals(p, self) ? 1000 : 0;
                }
                // Adversarial effect (Burn/Removal-on-player) — pick the
                // closest-to-lethal opponent. Lower life = higher score.
                // At a table the biggest threat that is offered: it first, then
                // the others still in the game ahead of the bot itself.
                if (ReferenceEquals(p, opponent)) return 1000 - p.LifeTotal;
                if (ReferenceEquals(p, self) || p.HasLost) return 0;
                return (int)Math.Min(500, OpponentThreat.Score(self, p) / 4);

            case Permanent c when c.IsEffectivelyCreature():
                var bigThreat = c.CombatDamagePower() * 10 + c.GetEffectiveToughness();
                if (Majik.Core.Combat.CombatAbilities.HasFlying(c)) bigThreat += 5;
                if (Majik.Core.Combat.CombatAbilities.HasTrample(c)) bigThreat += 5;
                if (Majik.Core.Combat.CombatAbilities.HasLifelink(c)) bigThreat += 8;
                if (Majik.Core.Combat.CombatAbilities.HasDeathtouch(c)) bigThreat += 3;
                // Intent-aware bumps. Removal+Burn weight combat damage more heavily so
                // the biggest opposing threat ranks highest. Pump+CombatTrick
                // prefer our attackers' damage over flat board stats.
                if (intent.HasAny(BotIntent.Removal | BotIntent.Burn))
                {
                    bigThreat += c.CombatDamagePower() * 5;                         // emphasise damage
                }
                if (intent.HasAny(BotIntent.Buff | BotIntent.CombatTrick))
                {
                    bigThreat += c.CombatDamagePower() * 3;                         // bias toward existing attackers
                }
                // For removal: opponent's biggest is BEST; ours is WORST.
                // For buff: ours is BEST; opponent's is WORST.
                var ownership = ReferenceEquals(c.Controller, self) ? 1 : -1;
                return preferSelf ? bigThreat * ownership : bigThreat * -ownership;

            // Counter an opposing entry that the effect can remove. Rank spells by their printed cost.
            case IStackObject entry when intent.HasAny(BotIntent.Counter):
                if (!TargetPoolDefaults.IsCounterable(entry)) return 0;
                if (ReferenceEquals(entry.Controller, self)) return -100;
                var spellCmc = entry is ISpell { Card: { } source } ? ManaCost.Parse(source.ManaCost ?? "").TotalValue : 0;
                return 100 + spellCmc * 10;

            case Cards.ICard card:
                // Generic non-creature permanent / card target. Score by
                // mana value as a "spend" proxy — bigger mana value = more
                // valuable target. Ownership flip same as creature.
                var cmc = ValueObjects.ManaCost.Parse(card.ManaCost ?? "").TotalValue;
                // Bounce / Discard / Mill: opponent's most-expensive card is best.
                if (intent.HasAny(BotIntent.Bounce | BotIntent.Discard | BotIntent.Mill))
                {
                    var oppOwned = ReferenceEquals(card.Controller, self) ? -1 : 1;
                    // A land has mana value 0 (CR 202.3a): the side still decides.
                    return (cmc * 5 + 1) * oppOwned;
                }
                var own = ReferenceEquals(card.Controller, self) ? 1 : -1;
                return preferSelf ? cmc * own : cmc * -own;

            default:
                return 0;
        }
    }

    private static bool LabelIsBuff(string label) =>
        label.Contains("you control")
        || label.Contains(" yours")
        || label.Contains("gains")
        || label.Contains("gain life")
        || label.Contains("draws")
        || label.Contains("you own");

    private static object? PickPlayerTarget(GameContext ctx, Player? opponent, bool preferSelf)
        => preferSelf ? (object?)ctx.Self : opponent;

    // The biggest threat's permanent first; the next opponent's when it has none.
    private static IEnumerable<Player> TargetSide(GameContext ctx, bool preferSelf) =>
        preferSelf ? [ctx.Self] : OpponentThreat.Rank(ctx, ctx.Self).Select(r => r.Opponent);

    private static object? PickCreatureTarget(GameContext ctx, bool preferSelf) =>
        TargetSide(ctx, preferSelf)
            .SelectMany(p => p.Zones.Battlefield.GetCards().Creatures()
                .OrderByDescending(c => c.CombatDamagePower() * 10 + c.GetEffectiveToughness()))
            .FirstOrDefault();

    private static object? PickPermanentTarget(GameContext ctx, bool preferSelf) =>
        TargetSide(ctx, preferSelf)
            .SelectMany(p => p.Zones.Battlefield.GetCards()
                .OrderByDescending(c => ValueObjects.ManaCost.Parse(c.ManaCost ?? "").TotalValue))
            .FirstOrDefault();

    /// <summary>Pick X = the largest value affordable from untapped mana
    /// after subtracting the printed non-X cost. Caps at 10 to avoid
    /// pathological "20-mana Hydroid Krasis on turn 6" type slow-thinking;
    /// the engine still validates legality.
    ///
    /// When the bot can lethal-face by spending more (e.g. Devil's Play
    /// {X}{R}: deals X damage to any target), pick the opponent's life
    /// total when that's >= 1 and we can pay it.</summary>
    public Task<int> ChooseXAsync(GameContext ctx, ICard source, CancellationToken ct = default)
    {
        if (ctx.SuggestedActivationX is not null && source is Permanent { IsPresentOnBattlefield: true } permanent)
            foreach (var ability in permanent.Abilities)
                if (ability is ActivatedAbility activation && AnnouncedTokenPolicy.ChooseActivationX(ctx, activation) is { } batch)
                    return Task.FromResult(batch);
        var definition = ctx.SpellDefinitions?.Invoke(source, ctx.Self);
        if (definition is not null && AimedByXPolicy.Applies(definition))
            return Task.FromResult(AimedByXPolicy.ChooseX(ctx, source, definition) ?? 0);
        if (definition is not null && AnnouncedTokenPolicy.ChooseX(ctx, source, definition) is { } tokens)
            return Task.FromResult(tokens);
        if (ctx.SuggestedActivationX is { } x) return Task.FromResult(x);
        var alternative = _lastProposed == source.InstanceId ? _lastProposedAlternative : null;
        // A spell whose definition reads no X (#4000) gains nothing from X.
        if (definition is { HasVariableX: false }
            && (CurrentCharacteristics.HasType(source, CardType.Instant) || CurrentCharacteristics.HasType(source, CardType.Sorcery)))
            return Task.FromResult(0);
        var available = LargestX(ctx, source, alternative);

        // Lethal-face heuristic: if there's an opponent at low life and the
        // card likely deals X damage, aim for exact-lethal.
        foreach (var (opp, _) in OpponentThreat.Rank(ctx, ctx.Self))
        {
            if (opp.LifeTotal > 0 && opp.LifeTotal <= available
                && Majik.Core.Costs.CostReduction.IsXAllowed(source, ctx.Self, opp.LifeTotal, alternative))
            {
                return Task.FromResult(opp.LifeTotal);
            }
        }

        // Otherwise just spend everything we have on X (within sanity cap).
        return Task.FromResult(LargestX(ctx, source, alternative, upTo: 10));
    }

    /// <summary>Modal-spell mode pick. Without per-card semantics, score
    /// each mode label by simple keyword sniffing:
    ///   + damage / destroy / counter — high value when opponent has board
    ///   + draw / scry / search       — always useful (utility)
    ///   + gain life / prevent        — value when our life is low
    ///   + create / put — board-build, valuable when our board is light
    /// Highest-scored index wins. Tie-break: first.</summary>
    /// <summary>CR 700.2 — multi-mode pick: see <see cref="BotModeChoice"/>.</summary>
    public async Task<IReadOnlyList<int>> ChooseModesAsync(
        GameContext ctx,
        IReadOnlyList<string> modes,
        int minModes,
        int maxModes,
        IReadOnlyList<BotIntent>? modeIntents = null,
        CancellationToken ct = default)
        => ModeJudge.Choose(ctx, ctx.Self, modes, [.. Enumerable.Range(0, modes.Count)], minModes, maximum: maxModes)
            ?? BotModeChoice.FromBestMode(
                await ChooseModeAsync(ctx, modes, modeIntents, ct).ConfigureAwait(false), modes.Count, minModes);

    // Nothing required only on the wrong side; no last life paid (CR 704.5a); no creature dead for X = 0 (CR 704.5f).
    // A modal spell is judged mode by mode (CR 700.2).
    private static bool Holds(GameContext ctx, ICard card, IAlternativeCost? alternative) =>
        CastJudge.WaitsForPhasingEntry(ctx, card)
        || CastJudge.WaitsForAttackedOpponentDiscount(ctx, card, alternative)
        || ctx.SpellDefinitions?.Invoke(card, ctx.Self) is { } definition
            && (CastJudge.WaitsForOwnMainBonus(ctx, card, definition)
                || !CastJudge.HasPayableAim(ctx, card, definition, alternative)
                || CastJudge.OnlyReachesTheWrongSide(definition, card, ctx)
                || !ModeJudge.Worthwhile(ctx, ctx.Self, card, definition, alternative: alternative)
                || CastJudge.WaitsToTapAGroup(ctx, card, definition)
                || GraveyardReturnPolicy.HoldsSpell(definition, card, ctx)
                || CastJudge.WaitsForAttackProtection(ctx, card, definition)
                || AttackerUntapPhasePairPolicy.HoldsSpell(ctx, definition)
                || TurnChangePolicy.HoldsSpell(definition, card, ctx.Self, ctx)
                || !AnnouncedTokenPolicy.WorthCasting(ctx, card, definition, alternative)
                || (definition.Effect is Definitions.EffectDef.GrantGraveyardFlashback
                    && !CastJudge.OpensOwnManaFlashback(ctx, card, alternative)))
        || LifeLossRule.Refuses(ctx, ctx.Self, new PriorityAction.CastSpell(card, [], AlternativeCost: alternative))
        || LifeLossRule.RefusesCast(ctx, ctx.Self, card, SpellOf(ctx, card), free: alternative is not (null or IFaceCastCost),
            alternative: alternative)
        || DiesAtZero(ctx, card, alternative);

    // Only an instant's or sorcery's own effect is read from its definition; a permanent's is on its abilities.
    private static Game.SpellDefinition? SpellOf(GameContext ctx, ICard card) =>
        CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery)
            ? ctx.SpellDefinitions?.Invoke(card, ctx.Self)
            : null;

    /// <summary>CR 107.3b, 704.5f: a creature that would be cast for X = 0 and has no toughness of its own.</summary>
    private static bool DiesAtZero(GameContext ctx, ICard card, IAlternativeCost? alternative) =>
        CastJudge.WastedAtZero(card) && (alternative is null or IFaceCastCost
            ? LargestX(ctx, card, alternative) == 0
            : alternative.AlternativeManaCost?.HasX != true);

    // The largest X whose TOTAL (X added, then every tax, reduction and minimum such as Trinisphere) the untapped sources
    // cover: the same function the client's bot uses.
    private static int LargestX(GameContext ctx, ICard source, IAlternativeCost? alternative, int upTo = int.MaxValue)
    {
        var cast = ctx.Stack.FindCast(source);
        var spend = Majik.Core.Game.CastSpend.ForChoosingX(source, ctx.Self, cast);
        var untapped = ctx.Self.Zones.Battlefield.GetCards()
            .OfType<Permanent>()
            .Where(p => !p.IsTapped)
            // CR 305.6 — null layers ⇒ printed-abilities fallback; same
            // rationale as CanAffordWithReserve.
            .Where(p => HasActivatableManaAbility(p, spend))
            .Count();
        // Subtract the EFFECTIVE non-X portion of the cost — the engine has
        // already required the (reduced) non-X cost paid; X mana sits on top.
        // CR 117.7 / 601.2f — a cost-reduction static (Goblin Electromancer,
        // affinity, Domain, …) lowers the generic portion of the spell's
        // non-X cost, leaving MORE mana for {X}. Mirror the cast pipeline's
        // CostReduction.GetEffectiveCost (the same layer SpellCastFlow pays
        // with) so the affordable-X math accounts for those reducers; using
        // the raw printed cost here makes the bot under-spend on X whenever a
        // reducer is in play. The {X} pip itself contributes 0 to TotalValue,
        // so the reduced TotalValue is exactly the non-X mana the bot must
        // hold back before sinking the rest into X.
        // CR 601.2f — the same single calculation the cast pays, for the way
        // of casting the bot proposed (an alternative cost when it chose one).
        return Majik.Core.Costs.CostReduction.LargestAffordableX(
            source, ctx.Self, ctx.AllPlayers, total => total.CheapestTotal <= untapped, upTo: Math.Min(untapped, upTo), alternative, cast?.Additional, ctx.ActivePlayer) ?? 0;
    }

    /// <summary>CR 601.2c / 700.2 (#3900) - only the modes the engine offers.</summary>
    public async Task<int> ChooseModeAmongAsync(
        GameContext ctx,
        IReadOnlyList<string> modes,
        IReadOnlyList<string?> unavailableReasons,
        IReadOnlyList<BotIntent>? modeIntents = null,
        CancellationToken ct = default)
    {
        var (offered, x) = AimedByXPolicy.ForecastModes(ctx, modes, BotModeChoice.Choosable(modes.Count, unavailableReasons), 1);
        if (ModeJudge.Choose(ctx, ctx.Self, modes, offered, 1, forecastX: x) is [var mode, ..]) return mode;
        if (offered.Count == 0 || offered.Count == modes.Count)
            return await ChooseModeAsync(ctx, modes, modeIntents, ct).ConfigureAwait(false);
        var best = await ChooseModeAsync(
            ctx, offered.Select(i => modes[i]).ToList(), SubIntents(modeIntents, offered), ct).ConfigureAwait(false);
        return offered[Math.Clamp(best, 0, offered.Count - 1)];
    }

    public async Task<IReadOnlyList<int>> ChooseModesAmongAsync(
        GameContext ctx,
        IReadOnlyList<string> modes,
        int minModes,
        int maxModes,
        IReadOnlyList<string?> unavailableReasons,
        IReadOnlyList<BotIntent>? modeIntents = null,
        CancellationToken ct = default)
    {
        var (offered, x) = AimedByXPolicy.ForecastModes(ctx, modes, BotModeChoice.Choosable(modes.Count, unavailableReasons), minModes);
        if (ModeJudge.Choose(ctx, ctx.Self, modes, offered, minModes, maximum: maxModes, forecastX: x) is { } judged) return judged;
        if (offered.Count == 0 || offered.Count == modes.Count)
            return await ChooseModesAsync(ctx, modes, minModes, maxModes, modeIntents, ct).ConfigureAwait(false);
        var best = await ChooseModeAsync(
            ctx, offered.Select(i => modes[i]).ToList(), SubIntents(modeIntents, offered), ct).ConfigureAwait(false);
        return BotModeChoice.FromOffered(best, offered, modes.Count, minModes);
    }

    private static IReadOnlyList<BotIntent>? SubIntents(IReadOnlyList<BotIntent>? intents, IReadOnlyList<int> offered)
        => intents is null || intents.Count == 0
            ? intents
            : offered.Select(i => i < intents.Count ? intents[i] : BotIntent.None).ToList();

    public Task<int> ChooseModeAsync(
        GameContext ctx,
        IReadOnlyList<string> modes,
        IReadOnlyList<BotIntent>? modeIntents = null,
        CancellationToken ct = default)
    {
        if (modes.Count == 0) return Task.FromResult(0);
        if (ModeJudge.ChooseLibraryKind(ctx.Self, modes, modeIntents) is { } kind) return Task.FromResult(kind);

        // Intent-aware path: when the bound SpellDefinition carried a
        // ModeIntents list parallel to modes, score by intent flags
        // against the live board / life state. The list may be shorter
        // than modes when a clause didn't bind to any known template —
        // we fall back to legacy label sniffing for those entries.
        var intents = modeIntents;
        var allIntentsNone = intents == null
            || intents.Count == 0
            || intents.All(i => i == BotIntent.None);
        if (allIntentsNone)
        {
            return Task.FromResult(LegacyChooseMode(ctx, modes));
        }

        var oppHasCreature = OpponentThreat.Others(ctx, ctx.Self)
            .Any(o => o.Zones.Battlefield.GetCards().Creatures().Any());
        var ourCreatureCount = ctx.Self.Zones.Battlefield.GetCards()
            .Creatures().Count();
        var ourLifeLow = ctx.Self.LifeTotal <= 8;
        // A counter mode needs an opposing spell to aim at (CR 601.2c): with
        // only abilities or its own spells on the stack it has no target.
        var opposingSpell = ctx.Stack?.GetAll().OfType<Majik.Core.Spells.ISpell>()
            .Any(s => !ReferenceEquals(s.Controller, ctx.Self) && TargetPoolDefaults.IsCounterable(s)) == true;

        var bestIdx = 0;
        var bestScore = int.MinValue;
        for (var i = 0; i < modes.Count; i++)
        {
            var intent = i < intents!.Count ? intents[i] : BotIntent.None;
            int score;
            if (intent == BotIntent.None)
            {
                // Per-mode fallback: this clause didn't classify; reuse
                // the legacy label-sniff score so the bot still has
                // signal even when neighboring modes are intent-tagged.
                score = LegacyScoreLabel(modes[i], oppHasCreature, ourCreatureCount, ourLifeLow);
            }
            else
            {
                score = ScoreIntentForState(intent, oppHasCreature, ourCreatureCount, ourLifeLow);
                if (intent == BotIntent.Counter && !opposingSpell) score -= 1000;
            }
            // Tiny bias toward earlier modes to break ties (printed order
            // often represents "default" choice).
            score += (modes.Count - i);
            if (score > bestScore) { bestScore = score; bestIdx = i; }
        }
        return Task.FromResult(bestIdx);
    }

    private int LegacyChooseMode(GameContext ctx, IReadOnlyList<string> modes)
    {
        var oppHasCreature = OpponentThreat.Others(ctx, ctx.Self)
            .Any(o => o.Zones.Battlefield.GetCards().Creatures().Any());
        var ourCreatureCount = ctx.Self.Zones.Battlefield.GetCards()
            .Creatures().Count();
        var ourLifeLow = ctx.Self.LifeTotal <= 8;

        var bestIdx = 0;
        var bestScore = int.MinValue;
        for (var i = 0; i < modes.Count; i++)
        {
            var score = LegacyScoreLabel(modes[i], oppHasCreature, ourCreatureCount, ourLifeLow);
            score += (modes.Count - i);
            if (score > bestScore) { bestScore = score; bestIdx = i; }
        }
        return bestIdx;
    }

    private static int LegacyScoreLabel(
        string mode, bool oppHasCreature, int ourCreatureCount, bool ourLifeLow)
    {
        var label = mode.ToLowerInvariant();
        var score = 0;
        if (oppHasCreature && (label.Contains("destroy")
            || label.Contains("damage") || label.Contains("exile target creature")
            || label.Contains("return target creature"))) score += 30;
        if (label.Contains("counter")) score += oppHasCreature ? 20 : 10;
        if (label.Contains("draw") || label.Contains("scry")) score += 15;
        if (label.Contains("search")) score += 12;
        if (ourLifeLow && (label.Contains("gain") && label.Contains("life")
            || label.Contains("prevent"))) score += 25;
        if (ourCreatureCount < 2 && (label.Contains("create")
            || label.Contains("put") && label.Contains("counter"))) score += 18;
        return score;
    }

    private static int ScoreIntentForState(
        BotIntent intent, bool oppHasCreature, int ourCreatureCount, bool ourLifeLow)
    {
        var score = 0;
        if (intent.HasAny(BotIntent.Removal | BotIntent.Burn | BotIntent.Bounce) && oppHasCreature) score += 30;
        if (intent.HasAny(BotIntent.Counter)) score += oppHasCreature ? 20 : 10;
        if (intent.HasAny(BotIntent.Wrath)) score += oppHasCreature ? 35 : -10;
        if (intent.HasAny(BotIntent.Draw | BotIntent.Cantrip)) score += 15;
        if (intent.HasAny(BotIntent.Tutor)) score += 12;
        if (intent.HasAny(BotIntent.Heal) && ourLifeLow) score += 25;
        if (intent.HasAny(BotIntent.Token) && ourCreatureCount < 2) score += 18;
        if (intent.HasAny(BotIntent.Ramp)) score += 10;
        if (intent.HasAny(BotIntent.Reanimate)) score += 12;
        return score;
    }

    public Task<IReadOnlyList<ITriggeredAbility>> OrderTriggersAsync(GameContext ctx, IReadOnlyList<ITriggeredAbility> mine, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ITriggeredAbility>>(mine.Any(trigger => TokenTriggerValue.Of(trigger) is not null)
            ? mine.OrderByDescending(trigger => TokenTriggerValue.Of(trigger) ?? 0).ToList() : mine.ToList());

    /// <summary>
    /// CR 106.4 / 601.2g — pick sources under the spend the payment uses: the
    /// spell being cast, or the ability whose cost this is. Delighted
    /// Halfling's coloured mana pays only a legendary spell, so it is not
    /// picked for any other (#3673). No pick: the engine's proposal; an answer
    /// that cannot pay is withdrawn (<see cref="Majik.Core.Payments.PaymentRequest.OrBackOut"/>).
    /// </summary>
    public Task<Majik.Core.Payments.PaymentAnswer> ChoosePaymentAsync(
        GameContext ctx, Majik.Core.Payments.PaymentRequest request, CancellationToken ct = default)
    {
        var sources = request.FloatingManaPays ? null : TryPickManaSources(ctx.Self, request.Mana, request.Cost.Spend);
        return Task.FromResult(request.OrBackOut(sources is { Count: > 0 }
            ? request.AnswerFrom(sources)
            : Majik.Core.Payments.PaymentAnswer.Proposed));
    }

    public Task<CombatPlan> DeclareAttackersAsync(GameContext ctx, IReadOnlyList<Permanent> eligibleAttackersAll, CancellationToken ct = default)
    {
        // Combat reads current types: a crewed Vehicle or an animated artifact
        // is weighed like any creature (CR 301.7, 613.1d). An animated land is
        // kept apart (it has no mana value the trade math keys off) and goes
        // through the simple tail at the end.
        var eligibleAttackers = eligibleAttackersAll
            .Where(p => !CurrentCharacteristics.HasType(p, CardType.Land) && p.IsEffectivelyCreature())
            .ToList();
        var animatedLandAttackers = eligibleAttackersAll
            .Where(p => CurrentCharacteristics.HasType(p, CardType.Land) && p.IsEffectivelyCreature())
            .ToList();
        // CR 508.1b, 802.3 — each attacker is declared against one of its own
        // legal defenders. The one the board is weighed against is the biggest
        // threat that can be attacked; the product's bot (Majik.Bot) spreads
        // its attackers over the table.
        var request = ctx.AttackDeclaration ?? new Majik.Core.Combat.AttackRequest(
            ctx.Self, eligibleAttackersAll, ctx.AllPlayers, null, Majik.Core.Combat.AttackRestrictionRegistryProvider.Current);
        var attackable = request.Defenders;
        var targets = OpponentThreat.Rank(ctx, ctx.Self)
            .Where(r => attackable.Contains(r.Opponent))
            .ToList();
        if (targets.Count == 0)
            return Task.FromResult(CombatPlan.None);
        var defender = AttackRewardPolicy.ByDefender(ctx, ctx.Self, request) is { } rewards
            ? targets.MaxBy(r => r.Score + rewards.GetValueOrDefault(r.Opponent)).Opponent
            : targets[0].Opponent;
        defender = CountedAttackPumpPolicy.SaferFocus(ctx.Self, request, defender, targets);
        object AimOf(Permanent attacker)
        {
            var legal = request.DefendersFor(attacker, attackable);
            return legal.Count == 0 || legal.Contains(defender) ? defender : legal[0];
        }
        var defenderCreatures = defender.Zones.Battlefield.GetCards()
            .Creatures().Where(c => !c.IsTapped).ToList();
        var ourBattlefield = ctx.Self.Zones.Battlefield.GetCards()
            .Creatures().ToList();

        // 1) Lethal this turn? Total unblocked damage vs defender life. If we
        //    can kill them now (assuming worst-case blocks absorb just
        //    enough to keep them alive), swing with everything — race won.
        var pump = AttackerPumpForecast.For(ctx.Self);
        var aimedAtDefender = eligibleAttackers.Concat(animatedLandAttackers).Where(attacker => AimOf(attacker) == defender);
        var unblockedDamage = pump?.UnblockedDamage([.. aimedAtDefender])
            ?? aimedAtDefender.Sum(CombatDamageAssignment.EstimateUnblockedDamage);
        var reach = unblockedDamage >= defender.LifeTotal;

        // 2) Are we under threat of lethal next turn? Compare the opposing board's unblocked
        //    damage with our life, assuming everything untaps and attacks. When true, we want defenders home.
        var theirs = defender.Zones.Battlefield.GetCards().Creatures().Where(attacker => OpponentThreat.CanAttackSeat(attacker, ctx.Self));
        var oppThreat = AttackerPumpForecast.For(defender)?.UnblockedDamage([.. theirs])
            ?? theirs.Sum(CombatDamageAssignment.EstimateUnblockedDamage);
        var threatenedNextTurn = oppThreat >= ctx.Self.LifeTotal;

        // 2a) Two-ply race lookahead. We can deal `unblockedDamage` this
        //     turn + same again on our next turn (back-of-envelope; ignores
        //     blocked attackers that die this turn). When 2× our reach >=
        //     opp's life AND opp's race-back (their 2× threat) < our life,
        //     we WIN the race even though it looks tight. Override the
        //     hold-back gate and swing with everything — race math beats
        //     defensive caution.
        var ourTwoTurnDamage = unblockedDamage * 2;
        var oppTwoTurnDamage = oppThreat * 2;
        var raceWonLookahead = ourTwoTurnDamage >= defender.LifeTotal
            && oppTwoTurnDamage < ctx.Self.LifeTotal;

        // 3) Compute the set of attackers to hold back as blockers when
        //    threatened. Greedy: pick the smallest set whose collective
        //    toughness can survive opp's biggest attackers. If not
        //    threatened, hold back nothing.
        var holdBack = new HashSet<Permanent>();
        if (threatenedNextTurn && !reach && !raceWonLookahead)
        {
            // Need at least one blocker per opp attacker that we can't
            // afford to let through. Greedy: pair our biggest survivors
            // with their biggest attackers. One that is tapped now untaps
            // before it attacks (CR 502.3).
            var theirAttackersBySize = theirs
                .OrderByDescending(c => c.CombatDamagePower()).ToList();
            var ourSurvivorsBySize = eligibleAttackers
                .Concat(ourBattlefield.Where(c => c.IsTapped))
                .Distinct()
                .OrderByDescending(c => c.GetEffectiveToughness())
                .ToList();
            foreach (var oppAtk in theirAttackersBySize)
            {
                var blocker = ourSurvivorsBySize
                    .Where(c => !holdBack.Contains(c))
                    .Where(c => !c.IsTapped) // tapped already can't block
                    .FirstOrDefault(c => c.GetEffectiveToughness() > oppAtk.CombatDamagePower());
                if (blocker != null) holdBack.Add(blocker);
            }
        }

        var attacks = new List<AttackerDeclaration>();
        HashSet<ICard>? reservedReturns = null;
        foreach (var atk in eligibleAttackers)
        {
            if (holdBack.Contains(atk)) continue;

            // Suicidal-attack guard: if every defender creature can
            // profitably kill the attacker (and attacker doesn't trade or
            // race), skip. Reach (lethal this turn) overrides. Two-ply
            // race-won also overrides — committing to the race is more
            // valuable than the trade we'd avoid.
            if (pump is null && !reach && !raceWonLookahead
                && !GraveyardReturnPolicy.AllowAttack(atk, IsSuicidalAttack(atk, defenderCreatures), ref reservedReturns)) continue;

            attacks.Add(new AttackerDeclaration(atk, AimOf(atk)));
        }

        // Swing animated manlands. They cost no card to lose (a tapped land), so attack with
        // them when we have lethal reach OR we're not defensively holding back
        // (not threatened next turn). A conservative posture that avoids
        // throwing a manland into a strictly-losing block when we need to keep
        // mana up — but it still pressures the opponent on open boards.
        if (reach || !threatenedNextTurn || raceWonLookahead)
        {
            foreach (var land in animatedLandAttackers)
            {
                attacks.Add(new AttackerDeclaration(land, AimOf(land)));
            }
        }

        if (pump is not null && !reach && !raceWonLookahead) PruneLosingAttacks(attacks, pump, request);

        // CR 508.1 — settle the rules on the whole declaration ("can't attack
        // alone", "attacks each combat if able") the engine's way.
        var declaring = ctx.AttackDeclaration is null ? ctx.Declaring(request) : ctx;
        var paidReward = SacrificeAttackPolicy.Improve(declaring, new CombatPlan(attacks));
        return Task.FromResult(AttackingTokenPolicy.Improve(declaring, CountedAttackPumpPolicy.Improve(declaring,
            UntappedLossPolicy.Improve(declaring, TollJudge.Attacks(declaring, GroupRemovalPolicy.KeepHome(declaring, paidReward))))));
    }

    private static void PruneLosingAttacks(List<AttackerDeclaration> attacks, AttackerPumpForecast pump, AttackRequest request)
    {
        // A removed attacker can take away the bonus that would have made another attack safe.
        int removed;
        do
        {
            var stats = pump.Project([.. attacks.Select(attack => attack.Attacker)]);
            HashSet<ICard>? reservedReturns = null;
            removed = attacks.RemoveAll(attack =>
            {
                var defender = Domain.DomainEvents.CreatureAttacksEvent.DefendingPlayerOf(attack.DefendingPlayerOrPlaneswalker);
                if (defender is null) return false;
                var (damage, toughness) = stats[attack.Attacker];
                // As in IsSuicidalAttack: one creature that wins doesn't keep a whole attack at home.
                var losing = false;
                foreach (var blocker in defender.Zones.Battlefield.CardsView.Creatures())
                {
                    if (!BlockLegality.CanBlock(blocker, attack.Attacker, request.Effects)) continue;
                    if (!DefenderWinsTrade(attack.Attacker, blocker, damage, toughness))
                        return !GraveyardReturnPolicy.AllowAttack(attack.Attacker, false, ref reservedReturns);
                    losing = true;
                }
                return !GraveyardReturnPolicy.AllowAttack(attack.Attacker, losing, ref reservedReturns);
            });
        } while (removed != 0 && attacks.Count != 0);
    }

    /// <summary>True when EVERY untapped opposing creature can profitably
    /// block this attacker (kill it without dying). Reach honored (defender
    /// flier counts as a potential blocker for our flier).</summary>
    private static bool IsSuicidalAttack(Permanent atk, IReadOnlyList<Permanent> defenders)
    {
        if (defenders.Count == 0 || Majik.Core.Combat.CombatAbilities.CantBeBlocked(atk)) return false;
        // Unblockable shortcut: flying with no flying/reach defenders.
        var hasFlying = Majik.Core.Combat.CombatAbilities.HasFlying(atk);
        if (hasFlying)
        {
            var blockers = defenders.Where(d =>
                Majik.Core.Combat.CombatAbilities.HasFlying(d)
                || Majik.Core.Combat.CombatAbilities.HasReach(d)).ToList();
            if (blockers.Count == 0) return false;
            return blockers.All(b => DefenderWinsTrade(atk, b));
        }
        return defenders.All(b => DefenderWinsTrade(atk, b));
    }

    private static bool DefenderWinsTrade(Permanent atk, Permanent blocker) =>
        DefenderWinsTrade(atk, blocker, atk.CombatDamagePower(), atk.GetEffectiveToughness());

    private static bool DefenderWinsTrade(Permanent atk, Permanent blocker, int attackDamage, int toughness)
    {
        // Defender "wins": blocker survives AND kills attacker.
        var blockDamage = blocker.CombatDamagePower();
        var atkKillsBlocker = attackDamage > 0 && (CombatAbilities.HasDeathtouch(atk)
            || attackDamage >= blocker.GetEffectiveToughness());
        var blockerKillsAtk = blockDamage > 0 && (CombatAbilities.HasDeathtouch(blocker)
            || blockDamage >= toughness);
        return blockerKillsAtk && !atkKillsBlocker;
    }

    public Task<BlockPlan> DeclareBlockersAsync(GameContext ctx, IReadOnlyList<Permanent> attackersAll, IReadOnlyList<Permanent> eligibleBlockersAll, CancellationToken ct = default)
    {
        var plan = TollJudge.Blocks(ctx, ProposeBlocks(ctx, attackersAll, eligibleBlockersAll));
        // CR 509.1b–c — settle restrictions and requirements across the entire declaration.
        var request = ctx.BlockDeclaration
            ?? new Majik.Core.Combat.BlockRequest(ctx.Self, attackersAll, eligibleBlockersAll);
        return Task.FromResult(request.Check(plan) is null ? plan : request.Repair(plan));
    }

    internal static BlockPlan ProposeBlocks(GameContext ctx, IReadOnlyList<Permanent> attackersAll,
        IReadOnlyList<Permanent> eligibleBlockersAll)
    {
        // Every attacking creature is blocked on its merits, whatever it was
        // before it became one. An animated land is not chosen as a blocker.
        var attackers = attackersAll.Where(p => p.IsEffectivelyCreature()).ToList();
        var assignments = new List<BlockerDeclaration>();
        var available = eligibleBlockersAll.Where(p => !CurrentCharacteristics.HasType(p, CardType.Land) && p.IsEffectivelyCreature()).ToList();

        // Sort attackers biggest-threat-first so best blockers get used on
        // the most dangerous creatures. Trample, lifelink and assignment size
        // weighted into the threat score; ties broken by mana value
        // (proxy for "what the spend is").
        var sorted = attackers
            .OrderByDescending(a => ThreatScore(a))
            .ThenByDescending(a => Cmc(a))
            .ToList();

        var incomingDamage = attackers.Sum(a => a.CombatDamagePower());
        var lethalIncoming = incomingDamage >= ctx.Self.LifeTotal;

        foreach (var atk in sorted)
        {
            var atkFirstStrike = Majik.Core.Combat.CombatAbilities.HasFirstStrike(atk)
                                  || Majik.Core.Combat.CombatAbilities.HasDoubleStrike(atk);
            var atkTrample = Majik.Core.Combat.CombatAbilities.HasTrample(atk);
            var atkDeathtouch = atk.CombatDamagePower() > 0 && CombatAbilities.HasDeathtouch(atk);
            var atkMenace = Majik.Core.Combat.CombatAbilities.HasMenace(atk)
                || Majik.Core.Combat.CombatDeclarationRules.MinBlockers(atk) > 1;
            // What its death gives back is no reason to let a lethal attack through.
            var wantsItDead = lethalIncoming || WorthKilling(atk);

            // CR 509.1b — only creatures that may legally block this attacker
            // (flying and reach, protection, "can't be blocked" effects, …).
            var able = available.Where(b => Majik.Core.Combat.BlockLegality.CanBlock(b, atk, null)).ToList();

            // 1. Deathtouch blocker (any toughness ≥ 1) profitably kills any
            //    attacker, except when first-strike would kill the blocker
            //    before its damage applies.
            var dtBlocker = able
                .Where(b => b.CombatDamagePower() > 0 && CombatAbilities.HasDeathtouch(b))
                .Where(b => wantsItDead && (!atkFirstStrike
                    || Majik.Core.Combat.CombatAbilities.HasFirstStrike(b)
                    || b.GetEffectiveToughness() > atk.CombatDamagePower()))
                .OrderBy(CombatLoss)            // sacrifice cheapest deathtoucher
                .FirstOrDefault();

            // 2. Safe block that ALSO kills attacker — survives + kills.
            //    First-strike asymmetry: attacker FS without our FS kills
            //    blocker before its damage applies (blocker doesn't kill).
            var safeKill = able
                .Where(b => wantsItDead && CanSurvive(b, atk, atkFirstStrike) && CanKill(b, atk, atkDeathtouch))
                .OrderBy(b => b.CombatDamagePower())            // preserve bigger blockers
                .FirstOrDefault();

            // Prefer deathtouch when both options exist and trade-cost is
            // similar (deathtoucher is usually the cheaper sacrifice).
            var preferDt = dtBlocker != null && (safeKill == null || CombatLoss(dtBlocker) < CombatLoss(safeKill));
            if (atkMenace) preferDt = false;      // menace requires 2 blockers

            if (preferDt)
            {
                assignments.Add(new BlockerDeclaration(dtBlocker!, atk));
                available.Remove(dtBlocker!);
                continue;
            }
            if (safeKill != null && !atkMenace)
            {
                assignments.Add(new BlockerDeclaration(safeKill, atk));
                available.Remove(safeKill);
                continue;
            }

            // 3. Profitable trade after the value each creature returns when it dies.
            var trade = able
                .Where(b => CanKill(b, atk, atkDeathtouch) && !CanSurvive(b, atk, atkFirstStrike))
                .Where(b => CombatLoss(atk) >= CombatLoss(b))
                .OrderBy(CombatLoss)
                .FirstOrDefault();
            if (trade != null && !atkMenace)
            {
                assignments.Add(new BlockerDeclaration(trade, atk));
                available.Remove(trade);
                continue;
            }

            // 4. Multi-blocker gang kill — pile two or more blockers if
            //    combined damage kills attacker AND it's a profitable trade
            //    (we trade ≤ attacker's CMC worth of creatures). Mandatory
            //    when attacker has menace (CR 702.110a — needs ≥ 2).
            var gangSize = Math.Max(2, Majik.Core.Combat.CombatDeclarationRules.MinBlockers(atk));
            var gang = PickGangBlock(able, atk, atkFirstStrike, atkDeathtouch, gangSize, ctx.Self.LifeTotal, incomingDamage);
            if (gang != null && (atkMenace && wantsItDead || ShouldGang(atk, gang, atkTrample, lethalIncoming)))
            {
                foreach (var b in gang)
                {
                    assignments.Add(new BlockerDeclaration(b, atk));
                    available.Remove(b);
                }
                if (atkTrample)
                {
                    // Trample still deals leftover, but reduce by gang toughness.
                    incomingDamage -= Math.Min(atk.CombatDamagePower(), gang.Sum(b => b.GetEffectiveToughness()));
                }
                else
                {
                    incomingDamage -= atk.CombatDamagePower();
                }
                lethalIncoming = incomingDamage >= ctx.Self.LifeTotal;
                continue;
            }

            // 5. Safe-but-doesn't-kill — smallest tough that survives.
            var safe = able
                .Where(b => CanSurvive(b, atk, atkFirstStrike) && (wantsItDead || !CanKill(b, atk, atkDeathtouch)))
                .OrderBy(b => b.GetEffectiveToughness())
                .FirstOrDefault();
            if (safe != null && !atkMenace)
            {
                assignments.Add(new BlockerDeclaration(safe, atk));
                available.Remove(safe);
                continue;
            }

            // 6. Chump — blocker dies, attacker lives. Only when otherwise
            //    lethal this combat step.
            if (lethalIncoming && !atkMenace)
            {
                var chump = able
                    .OrderBy(b => Cmc(b))
                    .FirstOrDefault();
                if (chump != null)
                {
                    assignments.Add(new BlockerDeclaration(chump, atk));
                    available.Remove(chump);
                    incomingDamage -= atkTrample ? Math.Max(0, atk.CombatDamagePower() - chump.GetEffectiveToughness()) : atk.CombatDamagePower();
                    lethalIncoming = incomingDamage >= ctx.Self.LifeTotal;
                    continue;
                }
            }
        }

        return new BlockPlan(assignments);
    }

    // ----- combat-block helpers -----

    /// <summary>Effective threat used to prioritise blocking order. Assigned damage is
    /// the dominant axis; trample + lifelink scale up to reflect the urgency
    /// of stopping them.</summary>
    private static int ThreatScore(Permanent c)
    {
        var p = c.CombatDamagePower();
        var score = p;
        if (Majik.Core.Combat.CombatAbilities.HasTrample(c)) score += 2;
        if (Majik.Core.Combat.CombatAbilities.HasLifelink(c)) score += 2;
        if (Majik.Core.Combat.CombatAbilities.HasDoubleStrike(c)) score += p;
        if (p > 0 && CombatAbilities.HasDeathtouch(c)) score += 1;
        return score;
    }

    private static int Cmc(Permanent c) => ManaCost.Parse(c.ManaCost ?? "").TotalValue;

    private static double CombatLoss(Permanent creature) => Cmc(creature) - TokenTriggerValue.DeathBatchPoints(creature) / 2;

    private static bool WorthKilling(Permanent creature)
    {
        var deathPayoff = TokenTriggerValue.DeathBatchPoints(creature);
        return deathPayoff == 0 || Cmc(creature) >= deathPayoff / 2;
    }

    /// <summary>True when blocker survives combat damage. Honors first-strike
    /// asymmetry: if attacker first-strikes and blocker doesn't, attacker
    /// damage applies before blocker can return fire — blocker dies unless
    /// its toughness exceeds the attacker's damage, since it dies before its own
    /// damage step. (Indestructible short-circuits this.)</summary>
    private static bool CanSurvive(Permanent blocker, Permanent attacker, bool attackerFirstStrike)
    {
        if (Majik.Core.Combat.CombatAbilities.HasIndestructible(blocker)) return true;
        var attackDamage = attacker.CombatDamagePower();
        var toughness = blocker.GetEffectiveToughness();
        var deathtouch = attackDamage > 0 && CombatAbilities.HasDeathtouch(attacker);
        var atkLethal = deathtouch || attackDamage >= toughness;
        if (attackerFirstStrike
            && !Majik.Core.Combat.CombatAbilities.HasFirstStrike(blocker)
            && !Majik.Core.Combat.CombatAbilities.HasDoubleStrike(blocker)
            && atkLethal)
        {
            return false;
        }
        return toughness > attackDamage && !deathtouch;
    }

    /// <summary>True when blocker's damage step kills attacker. Deathtouch
    /// shortcuts to any non-zero damage. First-strike asymmetry: if attacker
    /// first-strikes and blocker doesn't, attacker's FS damage step happens
    /// first; if it would kill the blocker, the blocker never reaches the
    /// regular damage step and can't deal damage at all.</summary>
    private static bool CanKill(Permanent blocker, Permanent attacker, bool attackerDeathtouch)
    {
        if (Majik.Core.Combat.CombatAbilities.HasIndestructible(attacker)) return false;

        var atkFirstStrike = Majik.Core.Combat.CombatAbilities.HasFirstStrike(attacker)
                              || Majik.Core.Combat.CombatAbilities.HasDoubleStrike(attacker);
        var blockerFirstStrike = Majik.Core.Combat.CombatAbilities.HasFirstStrike(blocker)
                                  || Majik.Core.Combat.CombatAbilities.HasDoubleStrike(blocker);
        if (atkFirstStrike && !blockerFirstStrike)
        {
            // Attacker damages blocker first; if lethal, blocker never deals damage.
            var atkDealsLethal = attackerDeathtouch || attacker.CombatDamagePower() >= blocker.GetEffectiveToughness();
            if (atkDealsLethal && !Majik.Core.Combat.CombatAbilities.HasIndestructible(blocker)) return false;
        }

        var blockDamage = blocker.CombatDamagePower();
        return blockDamage > 0 && (CombatAbilities.HasDeathtouch(blocker)
            || blockDamage >= attacker.GetEffectiveToughness());
    }

    /// <summary>Picks the smallest set of blockers whose combined damage kills
    /// the attacker. Returns null when no legal gang exists.</summary>
    private static List<Permanent>? PickGangBlock(
        List<Permanent> available, Permanent atk,
        bool atkFirstStrike, bool atkDeathtouch,
        int minSize, int defenderLife, int incomingDamage)
    {
        var pool = available
            .OrderBy(b => Cmc(b))       // cheapest first — minimise loss
            .ThenBy(b => b.CombatDamagePower())
            .ToList();
        if (pool.Count < minSize) return null;

        // Deathtouch on attacker means ANY damage from attacker kills its
        // blocker. So all gang blockers die regardless of their toughness.
        // Greedy: take smallest blockers whose combined damage ≥ attacker
        // toughness.
        var picked = new List<Permanent>();
        var combinedDamage = 0;
        foreach (var b in pool)
        {
            picked.Add(b);
            combinedDamage += b.CombatDamagePower();
            if (combinedDamage >= atk.GetEffectiveToughness() && picked.Count >= minSize) break;
        }
        return combinedDamage >= atk.GetEffectiveToughness() && picked.Count >= minSize ? picked : null;
    }

    /// <summary>Gang-block is worth it if the lost blockers' combined value is
    /// less than the attacker's, or if we'd otherwise die.</summary>
    private static bool ShouldGang(Permanent atk, List<Permanent> gang, bool atkTrample, bool lethalIncoming)
    {
        if (lethalIncoming) return true;
        if (atkTrample) return false;     // trample punishes gang-blocks
        return gang.Sum(CombatLoss) <= CombatLoss(atk);
    }

    public Task<IReadOnlyList<ICard>> ChooseCardsToBottomAsync(
        GameContext ctx, IReadOnlyList<ICard> hand, int countToBottom, CancellationToken ct = default)
    {
        // Heuristic: bottom the most expensive cards first.
        var sorted = hand.OrderByDescending(c =>
                Majik.Core.ValueObjects.ManaCost.Parse(c.ManaCost ?? "").TotalValue)
            .Take(countToBottom).ToList();
        return Task.FromResult<IReadOnlyList<ICard>>(sorted);
    }

    /// <summary>
    /// Default all-to-bottom. Future improvement: keep cards that combo with
    /// current hand / board state (e.g. curve-fillers, payoffs already in hand).
    /// For v1 this matches the pre-agent default in <c>OracleSpellBinder.ScryNSpell</c>.
    /// </summary>
    public Task<ScryAction.ScryDecision> ChooseScryDecisionAsync(
        GameContext? ctx, IReadOnlyList<ICard> peeked, CancellationToken ct = default)
        => Task.FromResult(new ScryAction.ScryDecision(
            ToBottom: peeked.ToList(),
            TopOrder: Array.Empty<ICard>()));

    /// <summary>
    /// Default all-to-graveyard. Future improvement: keep cards needed on top
    /// (e.g. lands when mana-screwed). For v1 this matches the pre-agent default
    /// in <c>OracleSpellBinder.SurveilSelfSpell</c> and <c>UndergroundMortuaryFactory</c>.
    /// </summary>
    public Task<SurveilAction.SurveilDecision> ChooseSurveilDecisionAsync(
        GameContext? ctx, IReadOnlyList<ICard> peeked, CancellationToken ct = default)
        => Task.FromResult(new SurveilAction.SurveilDecision(
            ToGraveyard: peeked.ToList(),
            TopOrder: Array.Empty<ICard>()));

    public Task<ICard?> ChooseLibraryPickAsync(
        GameContext? ctx, IReadOnlyList<ICard> candidates, string kindLabel, bool optional, CancellationToken ct = default)
        => Task.FromResult(ctx?.IsQualifiedSearchPick == true
            ? ModeJudge.PickQualifiedSearch(ctx.Self, candidates)
            : ctx?.LibraryDistribution?.ToBattlefield == true
            ? HandEntryPolicy.Best(candidates, optional)
            : candidates.Count > 0 ? candidates[0] : null);

    /// <summary>
    /// CR 701.15 — reveal-and-choose heuristic. Picks the highest-mana-
    /// value eligible card (biggest tempo / card-quality from the
    /// shipped reveal pile). Returns <see langword="null"/> when the
    /// eligible set is empty — works for both mandatory (no legal pick)
    /// and optional ("you may" decline) clauses. Aggressive accept is
    /// the right posture: every reveal-and-choose card in the audit
    /// (Malevolent Rumble, Impulse, See the Unwritten, Ancient
    /// Stirrings) is a card-advantage upgrade — declining squanders the
    /// effect.
    /// </summary>
    public Task<ICard?> ChooseFromRevealedAsync(
        GameContext? ctx,
        IReadOnlyList<ICard> revealed,
        IReadOnlyList<ICard> eligible,
        bool optional,
        string label,
        CancellationToken ct = default)
    {
        if (eligible == null || eligible.Count == 0)
            return Task.FromResult<ICard?>(null);
        var pick = eligible
            .OrderByDescending(c => Majik.Core.ValueObjects.ManaCost.Parse(c.ManaCost ?? "").TotalValue)
            .First();
        return Task.FromResult<ICard?>(pick);
    }

    // PLAN 01 (Slice G) — the bespoke ChooseGiftRecipientAsync override is
    // gone. The gift recipient now flows through this agent's ChooseAsync as
    // an optional PickOne over the opponent pool; ChooseAsync already returns
    // the first candidate for a non-empty optional pick, preserving the bot's
    // most-aggressive "promise the gift to the first opponent" posture (every
    // printed Gift spell's upgrade clause dominates the small-token cost in
    // static evaluation — same posture as the Ascend / Spectacle prompts).

    /// <summary>
    /// Smarter Yes/No heuristics, intent-keyed. Upside intents always
    /// accept; downside intents always decline; CostToDecline accepts only
    /// when the cost looks affordable (heuristic: accept). CheatIntoPlay
    /// accepts (the spec is "you may put a big creature for free" which is
    /// almost never a mistake — same rationale as the bot's Sneak Attack
    /// posture). Falls back to the legacy auto-accept default for unknown
    /// intent.
    /// </summary>
    /// <summary>
    /// PLAN 01 (Slice C) — declarative choice sink. Routes Yes/No through
    /// this agent's intent-aware <see cref="ChooseYesNoAsync(string,BotIntent,CancellationToken)"/>
    /// policy; PickOne/PickN return the first candidate(s) (or decline when
    /// optional), matching the agent's first-pick posture on the bespoke
    /// methods that don't carry a richer heuristic.
    /// </summary>
    public Task<IReadOnlyList<object>> ChooseAsync(
        GameContext ctx, ChoiceRequest req, CancellationToken ct = default)
    {
        var candidates = req.Candidates ?? Array.Empty<object>();
        if (SpellCopyPolicy.ChooseDemonstrateOpponent(ctx, req) is { } recipient) return Task.FromResult(recipient);
        if (ManaColorChoicePolicy.Choose(ctx, req) is { } mana) return Task.FromResult(mana);
        // CR 603.12 / 701.21 — the policy shared with the client's bot.
        if (SacrificeTradePolicy.TryChoose(ctx, req, out var policyAnswer))
            return Task.FromResult(policyAnswer);
        // CR 701.34 — proliferate: the policy shared with the client's bot.
        if (ProliferatePolicy.TryChoose(req, out var proliferateAnswer))
            return Task.FromResult(proliferateAnswer);
        // CR 701.38a — a ballot: the policy shared by both bots.
        if (VotePolicy.TryChoose(req, out var voteAnswer))
            return Task.FromResult(voteAnswer);
        // CR 702.16 — a protection chosen as an instruction resolves: the policy shared by both bots.
        if (ProtectionChoicePolicy.TryChoose(ctx, req, out var protectionAnswer))
            return Task.FromResult(protectionAnswer);
        // CR 508.7 — where an attack is moved to: the policy shared by both bots.
        if (AttackingTokenPolicy.ChooseDefender(ctx, req) is { } entryDefender)
            return Task.FromResult(entryDefender);
        if (AttackReselectionPolicy.TryChoose(ctx, req, out var reselected))
            return Task.FromResult(reselected);
        // What a tap cost taps: the policy shared by both bots.
        if (req.Legends is { } legends)
            return Task.FromResult(legends.RankedAnswer());
        if (TapCostPolicy.TryChoose(ctx, req, out var tapAnswer))
            return Task.FromResult(tapAnswer);
        // A card discarded as a cost: the policy shared by both bots.
        if (DiscardCostPolicy.TryChoose(req, out var discardAnswer))
            return Task.FromResult(discardAnswer);
        // Graveyard cards exiled as a cost: the policy shared by both bots.
        if (GraveyardExileCostPolicy.TryChoose(req, out var exileAnswer))
            return Task.FromResult(exileAnswer);
        // Several hand cards put onto the battlefield: the policy shared by both bots.
        if (HandEntryPolicy.TryChoose(req, out var entryAnswer))
            return Task.FromResult(entryAnswer);
        // What pays part of a total cost (delve, improvise, convoke): the
        // policy shared by both bots.
        if (TotalCostPaymentPolicy.TryChoose(req, out var partAnswer))
            return Task.FromResult(partAnswer);
        // Which option of an "or" cost to pay: the policy shared by both bots.
        if (CostOptionPolicy.TryChoose(req, out var optionAnswer))
            return Task.FromResult(optionAnswer);
        // #3880 — a pick made for another player goes against them.
        if (PickForAnotherPlayer.TryChoose(req, out var againstThem))
            return Task.FromResult(againstThem);
        // #4784 — a choice of player at a table: the policy shared by both bots.
        if (OpponentThreat.TryChoosePlayers(ctx, req, out var playerAnswer))
            return Task.FromResult(playerAnswer);
        if (req.Kind == ChoiceKind.YesNo)
        {
            return YesNoAsync();

            async Task<IReadOnlyList<object>> YesNoAsync() =>
                await ChooseYesNoAsync(req.Description, req.Intent, ct).ConfigureAwait(false)
                    ? (candidates.Count > 0 ? new[] { candidates[0] } : new object[] { true })
                    : Array.Empty<object>();
        }
        // CR 514.1 — a discard of exactly N cards (the cleanup discard): the
        // same highest-mana-value posture as ChooseFromHandAsync's discard.
        if (req.Kind == ChoiceKind.PickN && req.Intent.HasAny(BotIntent.Discard)
            && candidates.Count > 0 && candidates.All(c => c is ICard))
        {
            IReadOnlyList<object> pitched = candidates.Cast<ICard>()
                .OrderByDescending(c => Majik.Core.ValueObjects.ManaCost.Parse(c.ManaCost ?? "").TotalValue)
                .Take(Math.Min(req.Min, candidates.Count))
                .Cast<object>().ToList();
            return Task.FromResult(pitched);
        }
        if (req.Optional && candidates.Count == 0)
            return Task.FromResult<IReadOnlyList<object>>(Array.Empty<object>());
        var take = Math.Max(req.Min, candidates.Count > 0 ? 1 : 0);
        IReadOnlyList<object> picked = candidates.Take(Math.Min(take, candidates.Count)).ToList();
        return Task.FromResult(picked);
    }

    /// <summary>CR 118.3, 605.3a — a cost asked while a spell or ability
    /// resolves, answered on its merits (<see cref="PaymentOfferPolicy"/>).</summary>
    public Task<bool> ChooseToPayAsync(GameContext? ctx, PaymentOffer offer, CancellationToken ct = default)
        => Task.FromResult(PaymentOfferPolicy.ShouldPay(offer));

    public Task<bool> ChooseYesNoAsync(
        string question,
        BotIntent intent,
        CancellationToken ct = default)
    {
        // Aggressive accept on net-upside intents (subsumes the default).
        if (intent.HasAny(BotIntent.CardAdvantage
                          | BotIntent.Buff
                          | BotIntent.Heal
                          | BotIntent.Tutor
                          | BotIntent.Draw
                          | BotIntent.Reanimate
                          | BotIntent.CheatIntoPlay
                          | BotIntent.Token
                          | BotIntent.Ramp))
        {
            return Task.FromResult(true);
        }
        // Hard decline on pure-downside intents.
        if (intent.HasAny(BotIntent.LoseLife | BotIntent.DiscardCost | BotIntent.BenefitsOpponent))
        {
            return Task.FromResult(false);
        }
        // CostToDecline ("unless you pay X") — pay only when the tax is
        // small (≤ 2 mana). The factory passes the relevant question
        // string through; richer cost-aware logic ships when the cost is
        // threaded into the prompt signature. v1 declines (i.e. doesn't
        // pay) → the active player takes the trigger's stated penalty.
        if (intent.HasAny(BotIntent.CostToDecline | BotIntent.CommanderToHand))
        {
            return Task.FromResult(false);
        }
        // Neutral / unclassified — accept (legacy auto-accept posture).
        return Task.FromResult(true);
    }

    /// <summary>
    /// Smarter hand-pick: for <see cref="BotIntent.Discard"/> the bot
    /// pitches the highest-CMC card (excess mana value, less playable
    /// late-game); a card cast free or put into play is
    /// <see cref="HandPickPolicy"/>'s.
    /// For everything else falls back to the deterministic first-card
    /// pick of <see cref="BaselineAnswers"/>.
    /// </summary>
    public Task<ICard?> ChooseFromHandAsync(
        Player chooser,
        IReadOnlyList<ICard> candidates,
        bool optional,
        BotIntent intent,
        CancellationToken ct = default)
    {
        if (candidates == null || candidates.Count == 0)
            return Task.FromResult<ICard?>(null);

        if (DiscardForDrawPolicy.Asks(optional, intent))
            return Task.FromResult(DiscardForDrawPolicy.Pick(chooser, candidates));

        if (intent.HasAny(BotIntent.Discard | BotIntent.DiscardCost))
        {
            // Pitch the highest-mana-value card — biggest excess MV that
            // we're least likely to cast organically next few turns.
            var pick = candidates
                .OrderByDescending(c => Majik.Core.ValueObjects.ManaCost.Parse(c.ManaCost ?? "").TotalValue)
                .First();
            return Task.FromResult<ICard?>(pick);
        }

        // The biggest creature or permanent: the policy shared by both bots.
        if (HandEntryPolicy.Asks(intent)) return Task.FromResult(HandEntryPolicy.Best(candidates, optional));
        // A card cast free, a land or an Equipment: the policy shared by both bots.
        if (HandPickPolicy.Judges(intent))
            return Task.FromResult(HandPickPolicy.Pick(chooser, candidates, optional, intent,
                CastJudge.WouldCast));

        // Fallback to deterministic first pick.
        return Task.FromResult<ICard?>(candidates[0]);
    }

    // #4610: IPlayerAgent has no default implementations. HeuristicBotAgent answers these
    // prompts as the interface used to answer for it (BaselineAnswers).

    public bool WantsSynthesizedTargetCandidates => false;

    public Majik.Core.Decisions.SeatKind Kind => Majik.Core.Decisions.SeatKind.Bot;

    public void NotifyActionReversed(string reason) { }

    public bool RepromptsAfterReversal => false;

    public Task<Player?> ChoosePlayerAsync(GameContext? ctx, IReadOnlyList<Player> candidates, string label, BotIntent intent = BotIntent.None, CancellationToken ct = default) =>
        ctx is not null && intent.HasAny(BotIntent.BenefitsTarget | BotIntent.Removal)
            ? Task.FromResult(OpponentThreat.PickPlayer(ctx.Self, candidates, intent))
            : BaselineAnswers.ChoosePlayerAsync(this, ctx, candidates, label, intent, ct);

    public Task<IReadOnlyList<int>> ChooseDamageDivisionAsync(GameContext? ctx, ICard source, int totalDamage, IReadOnlyList<object> targets, CancellationToken ct = default) =>
        BaselineAnswers.ChooseDamageDivisionAsync(this, ctx, source, totalDamage, targets, ct);

    public Task<IReadOnlyList<int>> ChooseCombatDamageAssignmentAsync(GameContext? ctx, Majik.Core.Combat.CombatDamageChoice choice, CancellationToken ct = default) =>
        BaselineAnswers.ChooseCombatDamageAssignmentAsync(this, ctx, choice, ct);

    public Task<ManaColor> ChooseColorAsync(GameContext? ctx, string sourceLabel, ManaColor fallback = ManaColor.White, CancellationToken ct = default) =>
        BaselineAnswers.ChooseColorAsync(this, ctx, sourceLabel, fallback, ct);

    public Task<ICard?> ChooseRevealCardFromHandAsync(GameContext? ctx, IReadOnlyList<ICard> matching, string matchLabel, CancellationToken ct = default) =>
        BaselineAnswers.ChooseRevealCardFromHandAsync(this, ctx, matching, matchLabel, ct);

    public Task<string> ChooseCardNameAsync(GameContext? ctx, CardNameRequest request, CancellationToken ct = default) =>
        BaselineAnswers.ChooseCardNameAsync(this, ctx, request, ct);

    public Task<string> ChooseCardNameAsync(GameContext? ctx, IReadOnlyList<string> suggested, string constraintLabel, string fallback = "", CancellationToken ct = default) =>
        BaselineAnswers.ChooseCardNameAsync(this, ctx, suggested, constraintLabel, fallback, ct);

    public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> orders, CancellationToken ct = default) =>
        BaselineAnswers.ChooseReplacementOrderAsync(this, ctx, orders, ct);

    public Task<bool> ChooseExploreKeepOnTopAsync(GameContext? ctx, ICard exploringCreature, ICard revealedCard, CancellationToken ct = default) =>
        BaselineAnswers.ChooseExploreKeepOnTopAsync(this, ctx, exploringCreature, revealedCard, ct);

    public Task<bool> ChooseClashTopOrBottomAsync(GameContext? ctx, ICard revealedCard, CancellationToken ct = default) =>
        BaselineAnswers.ChooseClashTopOrBottomAsync(this, ctx, revealedCard, ct);

    public Task<bool> ChooseYesNoAsync(GameContext? ctx, string question, string? sourceCardName, CancellationToken ct = default) =>
        SpellCopyPolicy.AcceptDemonstrate(ctx) is { } canCopy ? Task.FromResult(canCopy)
            : ctx?.HandRedrawCount is { } count ? Task.FromResult(DiscardForDrawPolicy.ShouldRedraw(ctx.Self, count))
            : ctx is { IsDeclarationPayment: true } ? Task.FromResult(true)
            : BaselineAnswers.ChooseYesNoAsync(this, ctx, question, sourceCardName, ct);

    public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct = default) =>
        BaselineAnswers.ChooseOptionalAsync(this, question, intent, sourceCardName, ct);

    public Task<IReadOnlyList<ICard>> ChooseAndOrderFromHandAsync(Player chooser, IReadOnlyList<ICard> candidates, int count, BotIntent intent, CancellationToken ct = default) =>
        BaselineAnswers.ChooseAndOrderFromHandAsync(this, chooser, candidates, count, intent, ct);

    public Task<ICard?> ChooseFromBattlefieldAsync(Player chooser, IReadOnlyList<ICard> candidates, bool optional, BotIntent intent, CancellationToken ct = default) =>
        BaselineAnswers.ChooseFromBattlefieldAsync(this, chooser, candidates, optional, intent, ct);

    public Task<IReadOnlyList<ICard>> ChooseSubsetToSacrificeAsync(GameContext? ctx, IReadOnlyList<ICard> candidates, int minCount, int maxCount, BotIntent intent = BotIntent.None, CancellationToken ct = default) =>
        BaselineAnswers.ChooseSubsetToSacrificeAsync(this, ctx, candidates, minCount, maxCount, intent, ct);

    public Task<(IReadOnlyList<ICard> PileOne, IReadOnlyList<ICard> PileTwo)> SplitIntoPilesAsync(GameContext? ctx, IReadOnlyList<ICard> objects, BotIntent intent = BotIntent.None, CancellationToken ct = default) =>
        BaselineAnswers.SplitIntoPilesAsync(this, ctx, objects, intent, ct);

    public Task<int> ChoosePileAsync(GameContext? ctx, IReadOnlyList<ICard> pileOne, IReadOnlyList<ICard> pileTwo, string label, BotIntent intent = BotIntent.None, CancellationToken ct = default) =>
        BaselineAnswers.ChoosePileAsync(this, ctx, pileOne, pileTwo, label, intent, ct);

    public Task<ICard?> ChooseFromPileAsync(Player chooser, IReadOnlyList<ICard> candidates, string pileLabel, bool optional, BotIntent intent, CancellationToken ct = default) =>
        BaselineAnswers.ChooseFromPileAsync(this, chooser, candidates, pileLabel, optional, intent, ct);
}
