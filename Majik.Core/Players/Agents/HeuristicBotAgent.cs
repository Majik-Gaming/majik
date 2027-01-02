using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Mana;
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
    private static readonly TurnCastPriceProbe TimedExileTurnPriceProbe = new();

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
            && (GroupTapPolicy.MayActBeforeAttackers(ctx) || AttackProtectionPolicy.HasPotentialPlay(ctx)
                || DeclarationRequirementPolicy.HasPotentialPlay(ctx) || TapOrUntapBeforeAttackers.MayAct(ctx));

        var attachmentCombatWindow = !sorceryWindow && !instantWindow && AttachedHostActionWorth.MayActInCombat(ctx);
        var ownCombat = ctx.CurrentPhase is Majik.Core.StateMachine.StepStateType.DeclareAttackers
            or Majik.Core.StateMachine.StepStateType.DeclareBlockers;

        var banWindow = !sorceryWindow && !instantWindow && !groupTapWindow && PermanentBanWorth.HasCombatWindow(ctx);

        // Its own combat is for the changes that end in cleanup, which wait for it (TurnChangePolicy).
        if (!sorceryWindow && !instantWindow && !groupTapWindow && !attachmentCombatWindow)
        {
            if (ctx.CurrentPhase is StepStateType.Upkeep or StepStateType.Draw or StepStateType.DeclareAttackers or StepStateType.DeclareBlockers
                && SharedActivation.IsOnBattlefield(ctx)
                && ProposeActivation(ctx, PickActivatedAbility(ctx, sharedOnly: true)) is { } shared)
                return Task.FromResult<PriorityAction>(shared);
            if (ProposeActivation(ctx, SkipTurnWorth.LethalInCombat(ctx)) is { } lethal)
                return Task.FromResult<PriorityAction>(lethal);
            if (ctx.CurrentPhase is StepStateType.BeginningOfCombat or StepStateType.DeclareAttackers
                && ColorChangeWorth.HasActivation(ctx.Self)
                && ProposeActivation(ctx, PickActivatedAbility(ctx, colorsOnly: true)) is { } recolor)
                return Task.FromResult<PriorityAction>(recolor);
            if (banWindow && ProposeActivation(ctx, PickActivatedAbility(ctx, banWindow: true)) is { } use)
                return Task.FromResult<PriorityAction>(use);
            if (ownCombat && ActivationCheck.HasCombatBoost(ctx.Self)
                && ProposeActivation(ctx, PickActivatedAbility(ctx, combatBoostOnly: true)) is { } boost)
                return Task.FromResult<PriorityAction>(boost);
            if (ctx.CurrentPhase == StepStateType.DeclareAttackers && TapOrUntapBeforeAttackers.MayAct(ctx)
                && ProposeActivation(ctx, PickActivatedAbility(ctx, tapOrUntapOnly: true)) is { } tapOrUntap)
                return Task.FromResult<PriorityAction>(tapOrUntap);
            return Task.FromResult<PriorityAction>(
                ownCombat && PickHighestPriorityCast(ctx, sorceryWindow: false, ownCombat: true) is { } trick
                && !BotLifePolicy.Refuses(trick, ctx.Self, ctx.AllPlayers, ctx.ActivePlayer) ? trick : PriorityAction.Pass);
        }

        // 1. Land drop (sorcery-speed only) — CR 305.2 cap is enforced by
        //    PriorityLoop's LandDropTracker; we rely on the failed-proposal
        //    memo to avoid spinning on a rejected land.
        if (sorceryWindow && PickLandDrop(ctx) is { } landDrop)
        {
            // A creature the land drop would spoil is cast while the land is still in hand (CR 603.4, 704.5f), also
            // before a dearer card, which can wait for the land.
            if (LandPlayPreference.CardIn(landDrop) is { } leaving && !groupTapWindow
                && ctx.Self.Zones.Hand.CardsView.Any(card => EntrySizePolicy.NeedsTheLandInHand(card, leaving, ctx.Self)))
            {
                var proposed = (_lastProposed, _lastProposedAlternative);
                if (PickHighestPriorityCast(ctx, sorceryWindow,
                        only: card => EntrySizePolicy.NeedsTheLandInHand(card, leaving, ctx.Self)) is { } first
                    && !BotLifePolicy.Refuses(first, ctx.Self, ctx.AllPlayers, ctx.ActivePlayer))
                {
                    _aim = TargetChoice.CommittedAim(ctx, first, activation: false);
                    return Task.FromResult<PriorityAction>(first);
                }
                (_lastProposed, _lastProposedAlternative) = proposed;
            }
            return Task.FromResult<PriorityAction>(landDrop);
        }

        // CR 603.7: this activation has to resolve before the cast it is meant to copy.
        if (!groupTapWindow && !attachmentCombatWindow && PickNextCastCopy(ctx) is { } setup)
        {
            var action = new PriorityAction.ActivateAbility(setup, []);
            if (!BotLifePolicy.Refuses(action, ctx.Self))
            {
                _lastAbilityProposed = setup.Id;
                return Task.FromResult<PriorityAction>(action);
            }
        }

        // 2. Highest-priority affordable spell across hand+graveyard.
        if ((!attachmentCombatWindow || ownCombat || groupTapWindow)
            && PickHighestPriorityCast(ctx, sorceryWindow, ownCombat: attachmentCombatWindow && ownCombat,
                groupTapOnly: groupTapWindow) is { } castAction
            && !BotLifePolicy.Refuses(castAction, ctx.Self, ctx.AllPlayers, ctx.ActivePlayer))
        {
            _aim = TargetChoice.CommittedAim(ctx, castAction, activation: false);
            return Task.FromResult<PriorityAction>(castAction);
        }

        // 3. CR 602 activated-ability hook.
        return Task.FromResult<PriorityAction>(
            ProposeActivation(ctx, PickActivatedAbility(ctx, groupTapWindow, attachmentCombatWindow, banWindow)) ?? PriorityAction.Pass);
    }

    private PriorityAction.ActivateAbility? ProposeActivation(GameContext ctx, IActivatedAbility? fired)
    {
        if (fired is null) return null;
        var activation = new PriorityAction.ActivateAbility(fired, []);
        if (BotLifePolicy.Refuses(activation, ctx.Self)) return null;
        _lastAbilityProposed = fired.Id;
        _station.Proposed(fired, ctx.Self);
        _sacrificedByActivation = [.. TargetPoolDefaults.SacrificedByCosts(fired), .. TargetChoice.LostBeforeTargets(ctx, fired)];
        _aim = TargetChoice.CommittedAim(ctx, activation, activation: true);
        return activation;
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
            && SeatCardView.Of(ctx.Self, card).MayKnowFace && LandPlay.WhyNot(card, ctx, backFace) is null
            && (backFace || LandPlayPreference.PlaysNow(card, ctx)) && LandPlayPreference.SparesCreatures(card, ctx.Self);
    }

    /// <summary>Score every castable spell across hand + graveyard, pick
    /// the highest-priority bid, and return the corresponding CastSpell
    /// action. Returns null when no spell is affordable.</summary>
    private PriorityAction.CastSpell? PickHighestPriorityCast(GameContext ctx, bool sorceryWindow, bool ownCombat = false,
        bool groupTapOnly = false, Func<ICard, bool>? only = null)
    {
        var hand = ctx.Self.Zones.Hand.GetCards();
        var graveyard = ctx.Self.Zones.Graveyard.GetCards();
        // CR 118.9 — cards in EXILE carrying a runtime exile-cast grant
        // (Ragavan / foretell / impulse) are castable from exile via
        // an ExileCastAlternativeCost. Pool only the exile cards whose grant
        // nominates the bot, so the probe surfaces the alt-cost bid.
        var exile = ctx.Self.Zones.Exile.GetCards()
            .Where(c => c is Card concrete
                && ReferenceEquals(concrete.RuntimeExileCastAllowedCaster, ctx.Self) && concrete.RuntimeExileCastHasBegun);
        var pool = hand.Concat(graveyard).Concat(exile)
            .Where(c => !CurrentCharacteristics.HasType(c, CardType.Land))
            .Where(IsCastableSpell)
            .Where(c => (sorceryWindow || IsInstantSpeed(c) || TurnCastPrice.OpensTiming(c, ctx))
                && (!groupTapOnly || !CastHold.All(CoreBotPolicies.CastHoldList.BeforeAttackers, new(ctx, ctx.Self, c, alternative: null))))
            .Where(c => !ownCombat || c is Card { Definition.HasSplitSpellFaces: true }
                || TurnCastPrice.OpensTiming(c, ctx) || IsCombatCast(c, ctx))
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
            && (!ownCombat || TurnCastPrice.OpensTiming(topCast, ctx) || IsCombatCast(topCast, ctx))
            && (!groupTapOnly || !CastHold.All(CoreBotPolicies.CastHoldList.BeforeAttackers, new(ctx, ctx.Self, topCast, alternative: null)))
            && (sorceryWindow || IsInstantSpeed(topCast) || TurnCastPrice.OpensTiming(topCast, ctx))
            && !_failedThisTurn.Contains(topCast.InstanceId)
            && TargetsExist(topCast, ctx))
        {
            pool.Add(topCast);
        }

        if (only is not null) pool = [.. pool.Where(only)];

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
            ctx, new PriorityAction.CastSpell(b.Card, [], AlternativeCost: b.Alt), view => Holds(view, b.Card, b.Alt))
            || CastHold.WorthOnlyKicked(CoreBotPolicies.CastHoldList.Engine, b.Card, b.Alt, ctx));
        if (best.Card == null) return null;
        best = CastSetup.First(CoreBotPolicies.CastSetupList.Engine, ctx, bids, best, (card, alt) => !CastJudge.AsAnnounced(ctx,
            new PriorityAction.CastSpell(card, [], AlternativeCost: alt), view => Holds(view, card, alt)));
        _lastProposed = best.Card.InstanceId;
        _lastProposedAlternative = best.Alt;
        return CastHold.PreferredOffer(CoreBotPolicies.CastHoldList.Engine, best.Card, best.Alt, ctx)
            ?? OfferedPrice(best.Card, best.Alt, ctx)
            ?? new PriorityAction.CastSpell(best.Card, [], AlternativeCost: best.Alt,
                AdditionalCosts: KickedSpellWorth.Payable(best.Card, best.Alt, ctx));
    }

    /// <summary>The cast for a keyword's price as the priority prompt offers it, so that a recorded game names the same
    /// offer (a card in a graveyard has its own). The card's own way comes before another effect's permission.</summary>
    private static PriorityAction.CastSpell? OfferedPrice(ICard card, IAlternativeCost? alternative, GameContext ctx)
    {
        if (alternative is not PrintedAlternativeCost price || TurnCastPrice.Of(price.Spec.Keyword) is null) return null;
        var dry = new OfferDryRun(ctx, ctx.Self.Game?.Services.Effects);
        foreach (var way in CastOptions.Candidates(ctx.Self, ctx, card).OrderBy(static way => way.ZonePermissionId is null ? 0 : 1))
            if (way.Alternative is PrintedAlternativeCost offered && offered.Spec.Equals(price.Spec)
                && ReferenceEquals(offered.NamedCard, price.NamedCard) && way.Additional is null && dry.Offer(way) is not null)
                return new PriorityAction.CastSpell(card, [], AlternativeCost: way.Alternative,
                    AdditionalCosts: KickedSpellWorth.Payable(card, way.Alternative, ctx), MdfcBackFace: way.BackFace)
                {
                    LibraryHaste = way.LibraryHaste,
                    ZonePermissionId = way.ZonePermissionId,
                    PermissionLife = way.PermissionLife,
                    PricedPermission = way.PricedPermission,
                    PermissionOfferId = way.Id,
                };
        return null;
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
                    && CanPay(ctx, card, mandatoryAlt, mandatoryTotal))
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
        if (ReferenceEquals(probe, TimedExileCastProbe) && TurnCastPrice.On(card) is not null)
            candidates = candidates.Concat(TimedExileTurnPriceProbe.CandidatesFor(card, ctx.Self, ctx));
        // CR 601.2h: the dry run also asks for what the printed price takes beside mana (two creatures to sacrifice).
        if (card is Card { Zone: ZoneType.Graveyard } fromGraveyard
            && Rules.PlayPermissions.OwnPrintedGraveyardWay(fromGraveyard) is { PrintedWay: not null } printed)
        {
            var dry = new OfferDryRun(ctx, ctx.Self.Game?.Services.Effects);
            if (CastOptions.Candidates(ctx.Self, ctx).Any(way => ReferenceEquals(way.Card, card) &&
                    way.ZonePermissionId == Rules.PlayPermissions.GraveyardPrintedWayId && dry.Offer(way) is not null))
                candidates = candidates.Append(printed.Cost ?? printed.GraveyardTerms!);
        }
        // CR 702.34a — a printed flashback is itself a cast way; optional probes offer granted ways.
        // The dry run also asks for its costs beside mana (three creatures to sacrifice).
        if (card.Zone == ZoneType.Graveyard && PrintedCastCosts.Flashback(card) is not null)
        {
            var dry = new OfferDryRun(ctx, ctx.Self.Game?.Services.Effects);
            candidates = candidates.Concat(CastOptions.FromGraveyard(card, ctx.Self, ctx)
                .Where(way => way.Id == CastOptions.FlashbackId && dry.Offer(way) is not null).Select(way => way.Alternative!));
        }
        // CR 702.187b — the cost itself knows whether this object was discarded this turn.
        if (card is Card { Zone: ZoneType.Graveyard, PrintedMayhem: { } mayhem }) candidates = candidates.Append(mayhem);
        foreach (var alt in candidates)
        {
            if (!alt.CanCastFor(card, ctx.Self)) continue;
            // CR 601.2f — the total the dispatcher pays (issue 3779).
            var total = Majik.Core.Costs.CostReduction.TotalCost(card, ctx.Self, ctx.AllPlayers, alt, activePlayer: ctx.ActivePlayer);
            if (!CanPay(ctx, card, alt, total)) continue;
            altBids.Add((total, alt));
        }
        return altBids;
    }

    private static bool CanPay(GameContext ctx, ICard card, IAlternativeCost alternative, ManaCost total) =>
        SharedManaPayment.CanPayWithTargets(ctx, card, alternative)
        ?? (TryPickManaSources(ctx.Self, total, Majik.Core.Mana.ManaSpendContext.ForProspectiveCast(card, ctx.Self)) != null
            || SharedManaPayment.CanBid(ctx, card, alternative));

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
        var futureValue = (int)FutureCastValue.Total(CoreBotPolicies.FutureCastValueList.Engine, ctx, card);
        var cheapestAlt = altBids
            // A keyword price that brings something is weighed whatever it costs.
            .Where(b => b.Cost.TotalValue < printedCost.TotalValue
                || b.Alt is PrintedAlternativeCost
                {
                    Spec.Keyword: AlternativePriceKeyword.Sneak or AlternativePriceKeyword.Dash
                        or AlternativePriceKeyword.Blitz
                })
            .OrderBy(b => b.Cost.TotalValue)
            .Cast<(ManaCost Cost, IAlternativeCost Alt)?>()
            .FirstOrDefault();
        // A price that brings something beside the saving leaves the mana cost in the bidding.
        var cheaperMana = cheapestAlt is { } price && TurnCastPrice.ManaOnly(price.Alt)
            && price.Alt is not PrintedAlternativeCost
            {
                Spec.Keyword: AlternativePriceKeyword.Evoke or AlternativePriceKeyword.Dash
                    or AlternativePriceKeyword.Blitz or AlternativePriceKeyword.Warp
            };
        var withTargets = SharedManaPayment.CanPayWithTargets(ctx, card);
        if (!cheaperMana && (sorceryWindow || IsInstantSpeed(card)) && withTargets != false
            && (CanAffordWithReserve(ctx.Self, printedCost, reserve, Majik.Core.Mana.ManaSpendContext.ForProspectiveCast(card, ctx.Self))
                || reserve == 0 && (withTargets == true || SharedManaPayment.CanBid(ctx, card))))
        {
            var intent = _cardRepository?.IntentFor(card.Name) ?? BotIntent.None;
            bids.Add((card, printedCost, null, printedCost.TotalValue
                + SequencingBonus(card, ctx, sorceryWindow, intent)
                + futureValue
                + vanillaPenalty));
        }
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
        if (untapped < reserve || untapped + self.SpendablePool(spend).Total < cost.CheapestTotal + reserve) return false;
        // A floating unit of the wrong color might not save a tap (CR 106.4).
        return TryPickManaSources(self, cost, spend) is { } sources && sources.Count <= untapped - reserve;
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

    private IActivatedAbility? PickActivatedAbility(GameContext ctx, bool groupTapWindow = false, bool attachmentCombatWindow = false,
        bool banWindow = false, bool sharedOnly = false, bool colorsOnly = false, bool combatBoostOnly = false,
        bool tapOrUntapOnly = false)
    {
        var self = ctx.Self;
        var abilities = self.Zones.Battlefield.GetCards()
            .SelectMany(c => c.Abilities.OfType<IActivatedAbility>())
            // Mana abilities are excluded — they don't fire as priority
            // actions; the mana-payment path consumes them.
            .Where(a => a is not IManaAbility && !SpellCopyPolicy.IsNextCastCopyActivation(a));
        if (!groupTapWindow && !attachmentCombatWindow && !banWindow && !combatBoostOnly
            && ActivationCheck.AdditionalCandidates(CoreBotPolicies.ActivationCheckList.Engine, self) is { } additional)
            abilities = abilities.Concat(additional);
        if (sharedOnly) abilities = abilities.Where(static ability => ability is ActivatedAbility { AnyPlayerMayActivate: true });
        if (colorsOnly) abilities = abilities.Where(ColorChangeWorth.IsActivation);
        if (combatBoostOnly) abilities = abilities.Where(ActivationCheck.IsCombatBoost);
        if (tapOrUntapOnly) abilities = abilities.Where(TapOrUntapWorth.NamesActivation);
        // Between the main phases only the actions that this moment is for.
        if (groupTapWindow || attachmentCombatWindow || banWindow)
            abilities = abilities.Where(a => (groupTapWindow || banWindow) && PermanentBanWorth.BansThisTurn(a)
                || a is ActivatedAbility { Definition: Definitions.ActivatedAbilityDef frame }
                    && (groupTapWindow && (GroupTapPolicy.IsGroup(frame.Effect)
                        || TapOrUntapWorth.Affects(frame.Effect, 0)
                        || frame.Effect is Definitions.EffectDef.RestrictCombat
                            { Requirement.Action: Definitions.DeclarationAction.Attack })
                        || attachmentCombatWindow && AttachedHostActionWorth.IsCombatActivation(frame.Effect)));
        var checks = CoreBotPolicies.ActivationCheckList.Engine;
        var candidates = abilities
            .Where(a => !_abilityFiredThisTurn.Contains(a.Id) || _station.Allows(a, self)
                || CreatureSacrificeActivationPolicy.Wins(a, self, ctx.AllPlayers) || ActivationCheck.MayRepeat(checks, a))
            .Where(a => ActivationCheck.AllAllow(checks, ctx, self, a))
            .ToList();
        // Take an immediate winning activation before another otherwise legal and useful one.
        return candidates.FirstOrDefault(a => CreatureSacrificeActivationPolicy.Wins(a, self, ctx.AllPlayers)
            || ActivationCheck.AnyUrgent(checks, ctx, a)) ?? candidates.FirstOrDefault();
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
        TurnChangePolicy.IsForCombat(card, game) || PhaseOutPolicy.ProtectsInCombat(game, card)
        || game.CurrentPhase == StepStateType.DeclareAttackers && TapOrUntapBeforeAttackers.IsCombatCast(card)
        || card is Card { Definition: { } definition } && ColorChangeWorth.ChangesColors(definition.Faces[0].Spell?.Effect);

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
            .ImmediateAbilities(p).Where(a => spend.Permits(SpendRestriction.ForAbilityOutput(a)) && !ManaAbility.TapsForNothing(a));
    }

    internal static bool HasActivatableManaAbility(Permanent p, Majik.Core.Mana.ManaSpendContext spend) => ActivatableManaAbilities(p, spend).Any();
    private static List<ICard>? TryPickManaSources(Player self, ManaCost cost, Majik.Core.Mana.ManaSpendContext spend)
    {
        // CR 107.4e (#3718) — a hybrid pip is paid by one of its halves: the
        // cost is affordable when one of its plain resolutions is.
        foreach (var plain in cost.HybridResolutions())
        {
            if (TryPickPlainManaSources(self, plain, spend) is { } picked && !StateChangeTargets.TapsCostTheLastLife(self, picked)) return picked;
        }
        return null;
    }

    private static List<ICard>? TryPickPlainManaSources(Player self, ManaCost cost, Majik.Core.Mana.ManaSpendContext spend)
    {
        // CR 106.4. If the pool covers the whole payment, no source need be searched or tapped.
        if (self.ManaPool.Total > 0 && cost.PhyrexianPips.Count == 0
            && self.SpendablePool(spend).CanPay(cost.ForPaymentBy(self))) return [];

        // CR 305.6 — same null-layers fallback as CanAffordWithReserve.
        // When the bot is wired with a ContinuousEffectsService accessor
        // in the future, switch from null to the real service here so
        // Blood-Moon-retyped lands are picked by their NEW mana profile.
        var pool = self.Zones.Battlefield.GetCards()
            .OfType<Permanent>()
            // CR 605.3a: a tapped token can still pay by its own sacrifice (an Eldrazi Spawn), which has no {T}.
            .Where(p => !p.IsTapped || p.IsToken)
            .Where(p => HasActivatableManaAbility(p, spend))
            .ToList();
        // CR 603.2e. What an Aura makes its host's tap cost, a land without one pays for nothing.
        if (pool.Exists(static p => StateChangeTargets.TapHarm(p) > 0)) pool = [.. pool.OrderBy(StateChangeTargets.TapHarm)];

        // One activation may supply several pips, but it still spends the source once (CR 106.1, 605.3a).
        // Ask the payment search when one source can make more than one mana, or mana is already floating. The
        // single-pip estimate below cannot compare a counted output with the other abilities on that source, and
        // counts no floating mana (CR 106.4).
        if (cost.PhyrexianPips.Count == 0
            && (self.ManaPool.Total > 0 || cost.CheapestTotal > 1
                && pool.Any(p => ActivatableManaAbilities(p, spend).Any(a => a.ManaGenerated.CheapestTotal > 1))))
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
        request = TargetChoice.Prepare(ctx, request, _sacrificedByActivation);
        if (TargetChoice.First(CoreBotPolicies.TargetChoiceList.Engine, ctx, ctx.Self, request, ref _aim) is { } picks)
            return Task.FromResult(TargetPriceChoice.Within(request, picks));
        return Task.FromResult(TargetPriceChoice.Within(request, EngineTargetRanking.Pick(ctx, request, _vanillaTracker)));
    }

    /// <summary>Pick X = the largest value affordable from untapped mana
    /// after subtracting the printed non-X cost. Caps at 10 to avoid
    /// pathological "20-mana Hydroid Krasis on turn 6" type slow-thinking;
    /// the engine still validates legality.
    ///
    /// When the bot can lethal-face by spending more (e.g. Devil's Play
    /// {X}{R}: deals X damage to any target), pick the opponent's life
    /// total when that's >= 1 and we can pay it.</summary>
    public Task<int> ChooseXAsync(GameContext ctx, ICard source, CancellationToken ct = default) =>
        Task.FromResult(EngineXChoice.Choose(ctx, source, _lastProposed == source.InstanceId ? _lastProposedAlternative : null));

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

    // Whether any rule keeps this cast back, for the way of casting the bot would announce.
    private static bool Holds(GameContext ctx, ICard card, IAlternativeCost? alternative) =>
        CastHold.Any(CoreBotPolicies.CastHoldList.Engine, new(ctx, ctx.Self, card, alternative));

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
        => Task.FromResult<IReadOnlyList<ITriggeredAbility>>(mine.Any(trigger => AmountForecast.ForTriggerOrdering(trigger) is not null
                || StandingGrantPolicy.ForUpkeepOrder(trigger) is not null)
            ? mine.OrderByDescending(AmountForecast.ExilesItsOwnGraveyardSource)
                .ThenBy(StandingGrantPolicy.ForUpkeepOrder)
                .ThenByDescending(trigger => AmountForecast.ForTriggerOrdering(trigger) ?? 0).ToList()
            : mine.ToList());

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
        if (CastManaDrawPolicy.Choose(ctx, request) is { } preferredPayment) return Task.FromResult(preferredPayment);
        var sources = request.FloatingManaPays ? null : TryPickManaSources(ctx.Self, request.Mana, request.Cost.Spend);
        return Task.FromResult(BotManaPolicy.EnginePayment(request, sources));
    }

    public Task<CombatPlan> DeclareAttackersAsync(GameContext ctx, IReadOnlyList<Permanent> eligibleAttackersAll, CancellationToken ct = default)
    {
        using var forecast = StandingDamageForecast.BeginCombatDecision(ctx.Self);
        // Combat reads current types: a crewed Vehicle or an animated artifact
        // is weighed like any creature (CR 301.7, 613.1d). An animated land is
        // kept apart (it has no mana value the trade math keys off) and goes
        // through the simple tail at the end.
        eligibleAttackersAll = StaticCombatPolicy.SurvivingAttacks(ctx.Self, eligibleAttackersAll);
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
        // CR 615.1. A seat no attacker's damage reaches is attacked only when that is so of every seat.
        var standing = StandingDamageForecast.Active(ctx.Self);
        if (standing && targets.Exists(Reached)) targets.RemoveAll(rating => !Reached(rating));
        bool Reached(OpponentThreat.Rating rating) => eligibleAttackersAll.Any(attacker => Reaches(attacker, rating.Opponent));
        static bool Reaches(Permanent attacker, object side) =>
            Arrives(attacker, side) > 0 || StandingDamageForecast.RemovesRedirectedDefender(attacker, side);
        static int Arrives(Permanent attacker, object side) =>
            StandingDamageForecast.Combat(attacker, null, side, attacker.CombatDamagePower());
        var watched = AttackRewardPolicy.WatchDeclaration(ctx.Self);
        var hitWatchers = CombatHitValue.CanMatter(ctx.Self);
        var defender = AttackRewardPolicy.ByDefender(ctx, ctx.Self, request) is { } rewards
            ? targets.MaxBy(r => r.Score + rewards.GetValueOrDefault(r.Opponent)).Opponent
            : targets[0].Opponent;
        defender = CountedAttackPumpPolicy.SaferFocus(ctx.Self, request, defender, targets);
        object AimOf(Permanent attacker)
        {
            var legal = request.DefendersFor(attacker, attackable);
            var aim = legal.Count == 0 || legal.Contains(defender) ? defender : legal[0];
            if (watched is null) return aim;
            if (Safe(aim)) return Richest(aim, legal);
            foreach (var other in legal)
                if (Safe(other)) return other;
            return aim;

            // CR 508.5: what the attack does to the player attacked. A defender the whole attack could finish is kept.
            object Richest(object chosen, IReadOnlyList<object> sides)
            {
                var most = watched.ForAttack(attacker, chosen).AimValue;
                foreach (var other in sides)
                    if (Safe(other) && watched.ForAttack(attacker, other).AimValue is var value && value > most
                        && eligibleAttackers.Sum(CombatDamageAssignment.EstimateUnblockedDamage) < defender.LifeTotal)
                        (chosen, most) = (other, value);
                return chosen;
            }

            bool Safe(object side)
            {
                var value = watched.ForAttack(attacker, side);
                return !value.Removes(attacker) && (value.LifeCost == 0 || value.LifeCost < ctx.Self.LifeTotal);
            }
        }
        var defenderCreatures = defender.Zones.Battlefield.GetCards()
            .Creatures().Where(c => !c.IsTapped).ToList();
        var ourBattlefield = ctx.Self.Zones.Battlefield.GetCards()
            .Creatures().ToList();

        // 1) Lethal this turn? Total unblocked damage vs defender life. If we
        //    can kill them now (assuming worst-case blocks absorb just
        //    enough to keep them alive), swing with everything — race won.
        var pump = AttackerPumpForecast.For(ctx.Self);
        var aimedAtDefender = eligibleAttackers.Concat(animatedLandAttackers).Where(attacker => AimOf(attacker) == defender
            && watched?.ForAttack(attacker, defender).Removes(attacker) != true);
        var unblockedDamage = pump?.UnblockedDamage([.. aimedAtDefender])
            ?? aimedAtDefender.Where(attacker => !standing || Arrives(attacker, defender) > 0)
                .Sum(CombatDamageAssignment.EstimateUnblockedDamage);
        if (watched is not null)
            unblockedDamage += aimedAtDefender.Sum(attacker => watched.ForAttack(attacker, defender).DefenderPressure);
        if (ctx.Self.Ring is { TemptCount: >= 4, RingBearer: { } bearer } && aimedAtDefender.Contains(bearer))
            unblockedDamage += RingChoices.OpenHitLifeLoss(bearer, defender, OpenDamageAgainst(bearer, defender));
        var reach = unblockedDamage >= defender.LifeTotal;

        static int OpenDamageAgainst(Permanent source, Player target) =>
            Arrives(source, target) * (CombatAbilities.HasDoubleStrike(source) ? 2 : 1);

        // 2) Are we under threat of lethal next turn? Compare the opposing board's unblocked
        //    damage with our life, assuming everything untaps and attacks. When true, we want defenders home.
        var theirs = defender.Zones.Battlefield.GetCards().Creatures().Where(attacker => OpponentThreat.CanAttackSeat(attacker, ctx.Self));
        var oppThreat = AttackerPumpForecast.For(defender)?.UnblockedDamage([.. theirs])
            ?? theirs.Sum(CombatDamageAssignment.EstimateUnblockedDamage);
        if (defender.Ring is { TemptCount: >= 4, RingBearer: { } opposingBearer } && theirs.Contains(opposingBearer))
            oppThreat += RingChoices.OpenHitLifeLoss(opposingBearer, ctx.Self, OpenDamageAgainst(opposingBearer, ctx.Self));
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
            && CombatRace.Survives(ctx.Self, eligibleAttackers, animatedLandAttackers, oppTwoTurnDamage);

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
                .Where(c => !BriefTokenPolicy.LeavesThisTurn(c)) // gone before it could block
                .OrderByDescending(c => c.GetEffectiveToughness())
                .ToList();
            foreach (var oppAtk in theirAttackersBySize)
            {
                var blocker = ourSurvivorsBySize
                    .Where(c => !holdBack.Contains(c))
                    .Where(c => !c.IsTapped) // tapped already can't block
                    .FirstOrDefault(c => CanSurvive(c, oppAtk, CombatAbilities.HasFirstOrDoubleStrike(oppAtk)));
                if (blocker != null) holdBack.Add(blocker);
            }
        }

        // CR 510.3a: the last opponent loses before any damage trigger can resolve.
        var winsBeforeDamageTriggers = reach && (hitWatchers || DamageEventCombatRisk.CanMatter(ctx.Self))
            && DamageEventCombatRisk.WinsThroughBlocks(ctx.Self, defender, eligibleAttackers
                .Where(attacker => !holdBack.Contains(attacker) && AimOf(attacker) == defender), defenderCreatures);
        List<Permanent> sent = [];
        var attacks = new List<AttackerDeclaration>();
        HashSet<ICard>? reservedReturns = null;
        foreach (var atk in eligibleAttackers)
        {
            if (holdBack.Contains(atk)) continue;
            if (hitWatchers && !winsBeforeDamageTriggers && AimOf(atk) is Player recipient
                && AttackRewardPolicy.OnOpenHit(atk, recipient) <= -SacrificeGain.Win / 2) continue;
            if (!reach && watched?.ForAttack(atk, AimOf(atk)) is { } risk && (risk.InstructionValue < 0 || risk.LifeCost > 0))
            {
                var worth = CombatDamageAssignment.EstimateUnblockedDamage(atk) + risk.DefenderPressure + risk.InstructionValue;
                // An attack that costs its own player more life than it can take is no attack.
                if (risk.InstructionValue < 0 && worth <= 0 || worth < risk.LifeCost) continue;
            }
            // An attack that deals nothing taps a possible blocker, unless attacking itself is worth something.
            if (standing && atk.CombatDamagePower() > 0 && RingChoices.DrawReward(atk) == 0
                && watched?.ForAttack(atk, AimOf(atk)) is not ({ InstructionValue: > 0 } or { DefenderPressure: > 0 })
                && (!Reaches(atk, AimOf(atk)) || StoppedAlone(atk))) continue;
            if (!winsBeforeDamageTriggers && DamageEventCombatRisk.KeepsAttackerHome(ctx.Self, atk, sent, defenderCreatures, AimOf(atk) as Player)) continue;

            // Suicidal-attack guard: if every defender creature can
            // profitably kill the attacker (and attacker doesn't trade or
            // race), skip. Reach (lethal this turn) overrides. Two-ply
            // race-won also overrides — committing to the race is more
            // valuable than the trade we'd avoid.
            if (pump is null && !reach && !raceWonLookahead
                && !GraveyardReturnPolicy.AllowAttack(atk,
                    IsSuicidalAttack(atk, defenderCreatures, request.Effects) && !BriefTokenPolicy.LeavesThisTurn(atk), ref reservedReturns)) continue;

            attacks.Add(new AttackerDeclaration(atk, AimOf(atk)));
            sent.Add(atk);
        }

        // CR 509.1b, 615.1. A single legal block can absorb a lone attack for free. With another attacker
        // available the same block may let damage through, and trample can reach the defender anyway.
        bool StoppedAlone(Permanent attacker) =>
            eligibleAttackersAll.Count == 1 && pump is null && AimOf(attacker) == defender
            && !CombatAbilities.HasTrample(attacker) && CombatDeclarationRules.MinBlockers(attacker) == 1
            && defenderCreatures.Any(blocker =>
                !CombatDeclarationRules.HasMarker(blocker, CombatDeclarationRules.CantBlockAloneKeyword)
                && BlockLegality.CanBlock(blocker, attacker, request.Effects)
                && Stops(attacker, blocker));

        static bool Stops(Permanent attacker, Permanent blocker)
        {
            var exchange = BlockKeywordForecast.ForPair(attacker, blocker);
            var toughness = exchange.BlockToughness(blocker);
            return toughness > 0 && (toughness > blocker.MarkedDamage || CombatAbilities.HasIndestructible(blocker))
                && exchange.AttackDamage(attacker) == 0;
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
                var aim = AimOf(land);
                if (hitWatchers && !winsBeforeDamageTriggers && aim is Player recipient
                    && AttackRewardPolicy.OnOpenHit(land, recipient) <= -SacrificeGain.Win / 2) continue;
                attacks.Add(new AttackerDeclaration(land, aim));
            }
        }

        if (pump is not null && !reach && !raceWonLookahead) PruneLosingAttacks(attacks, pump, request);

        // CR 508.1 — settle the rules on the whole declaration ("can't attack
        // alone", "attacks each combat if able") the engine's way.
        var declaring = ctx.AttackDeclaration is null ? ctx.Declaring(request) : ctx;
        var paidReward = SacrificeAttackPolicy.Improve(declaring, new CombatPlan(attacks));
        var safe = DepartureAttacks.KeepHome(ctx.Self, GroupRemovalPolicy.KeepHome(declaring, paidReward));
        // CR 508.1c–d: settle restrictions and requirements after the forecast prunes the plan.
        safe = watched?.KeepSafe(safe) ?? safe;
        var plan = AttackingTokenPolicy.Improve(declaring, CountedAttackPumpPolicy.Improve(declaring,
            UntappedLossPolicy.Improve(declaring, TollJudge.Attacks(declaring, safe))));
        return Task.FromResult(MillHandPolicy.ReserveDraw(declaring, plan));
    }

    private static void PruneLosingAttacks(List<AttackerDeclaration> attacks, AttackerPumpForecast pump, AttackRequest request)
    {
        // A removed attacker can take away the bonus that would have made another attack safe.
        int removed;
        do
        {
            var stats = pump.Project([.. attacks.Select(attack => attack.Attacker)], out var combat);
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
                    if (!(combat?.CanBlock(blocker, attack.Attacker, request.Effects)
                        ?? BlockLegality.CanBlock(blocker, attack.Attacker, request.Effects))) continue;
                    if (!(combat?.DefenderWinsTrade(attack.Attacker, blocker, damage, toughness)
                        ?? DefenderWinsTrade(attack.Attacker, blocker, damage, toughness)))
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
    private static bool IsSuicidalAttack(Permanent atk, IReadOnlyList<Permanent> defenders, ContinuousEffectsService? effects)
    {
        if (defenders.Count == 0 || Majik.Core.Combat.CombatAbilities.CantBeBlocked(atk)) return false;
        if (RingChoices.HasStage(atk, 1))
        {
            var canBeBlocked = false;
            foreach (var blocker in defenders)
            {
                if (!BlockLegality.CanBlock(blocker, atk, effects)) continue;
                if (RingChoices.SpendsBlocker(atk, blocker) || !DefenderWinsTrade(atk, blocker)) return false;
                canBeBlocked = true;
            }
            return canBeBlocked;
        }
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
        var duel = BlockKeywordForecast.ForPair(atk, blocker);
        var blockDamage = duel.BlockDamage(blocker, toughness);
        var blockerToughness = duel.BlockToughness(blocker);
        attackDamage = duel.AttackDamage(atk, attackDamage, toughness);
        toughness = duel.AttackToughness(atk, toughness);
        var atkKillsBlocker = blockerToughness <= 0
            || attackDamage > 0 && (CombatAbilities.HasDeathtouch(atk) || attackDamage >= blockerToughness)
            || WatchedDamageValue.DestroysAfterDamage(atk, blocker, attackDamage);
        // A trigger that destroys whatever is dealt damage lets a small creature trade with a big one.
        if (WatchedDamageValue.DestroysAfterDamage(blocker, atk, blockDamage))
            return !atkKillsBlocker || CombatLoss(blocker) < CombatLoss(atk)
                && (!StrikesFirst(atk) || StrikesFirst(blocker));
        var blockerKillsAtk = blockDamage > 0 && (CombatAbilities.HasDeathtouch(blocker)
            || blockDamage >= toughness);
        return blockerKillsAtk && !atkKillsBlocker;
    }

    public Task<BlockPlan> DeclareBlockersAsync(GameContext ctx, IReadOnlyList<Permanent> attackersAll, IReadOnlyList<Permanent> eligibleBlockersAll, CancellationToken ct = default)
    {
        using var forecast = StandingDamageForecast.BeginCombatDecision(ctx.Self);
        var plan = TollJudge.Blocks(ctx, ProposeBlocks(ctx, attackersAll, eligibleBlockersAll));
        plan = StandingDamageForecast.SpareChumpBlock(ctx, attackersAll, plan);
        // CR 509.1b–c — settle restrictions and requirements across the entire declaration.
        var request = ctx.BlockDeclaration
            ?? new Majik.Core.Combat.BlockRequest(ctx.Self, attackersAll, eligibleBlockersAll);
        if (request.Check(plan) is not null) plan = request.Repair(plan);
        plan = BlockChangeValue.Choose(ctx, request, plan);
        return Task.FromResult(DepartureBlocks.KeepAlive(ctx, request, plan));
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
        var watchedHits = CombatHitValue.CanMatter(ctx.Self) ? WatchedHits(ctx, attackers) : null;
        var incomingPoison = watchedHits?.Values.Sum(hit => hit.Poison) ?? 0;
        var sorted = watchedHits is null ? attackers.OrderByDescending(ThreatScore).ThenByDescending(Cmc).ToList()
            : RankWatchedAttackers(attackers, watchedHits);

        var standing = StandingDamageForecast.Active(ctx.Self);
        // What comes in and what a block stops are counted alike: each hit of double strike, or neither.
        var countsHits = standing || BlockKeywordForecast.CanChangeCombat(attackers);
        var incomingDamage = countsHits ? attackers.Sum(OpenDamage) : attackers.Sum(a => a.CombatDamagePower());
        if (attackers.FirstOrDefault()?.Controller?.Ring is { TemptCount: >= 4, RingBearer: { } attackingBearer }
            && attackers.Contains(attackingBearer))
            incomingDamage += RingChoices.OpenHitLifeLoss(attackingBearer, ctx.Self, OpenDamage(attackingBearer));
        var lethalIncoming = incomingDamage >= ctx.Self.LifeTotal;
        var departures = ctx.Self.Game?.Services.Triggers;
        var watched = departures?.HasWatchedDepartures == true;

        foreach (var atk in sorted)
        {
            var atkFirstStrike = Majik.Core.Combat.CombatAbilities.HasFirstStrike(atk)
                                  || Majik.Core.Combat.CombatAbilities.HasDoubleStrike(atk);
            var atkTrample = Majik.Core.Combat.CombatAbilities.HasTrample(atk);
            var atkDeathtouch = CombatAbilities.HasDeathtouch(atk);
            var atkMenace = Majik.Core.Combat.CombatAbilities.HasMenace(atk)
                || Majik.Core.Combat.CombatDeclarationRules.MinBlockers(atk) > 1;
            // What its death gives back is no reason to let a lethal attack through.
            var hit = watchedHits?.GetValueOrDefault(atk) ?? default;
            var lethalHit = hit.Poison > 0 && incomingPoison + ctx.Self.PoisonCounters >= Player.LethalPoisonCounters;
            var wantsItDead = lethalIncoming || lethalHit || WorthKilling(atk);

            // CR 509.1b — only creatures that may legally block this attacker
            // (flying and reach, protection, "can't be blocked" effects, …).
            var able = available.Where(b => Majik.Core.Combat.BlockLegality.CanBlock(b, atk, null)
                && !DamageEventCombatRisk.BlockLoses(ctx.Self, b, atk)
                && !BlockChangeValue.BlockLoses(ctx.Self, b, atk)
                && (!watched || !DepartureWatchValue.BlockLoses(ctx.Self, b, atk))).ToList();
            var projected = DamageReceivedWorth.CanMatter(ctx.Self)
                ? able.ToDictionary(blocker => blocker, blocker => DamageReceivedWorth.OfSafeBlock(blocker, atk))
                : null;

            bool Survives(Permanent blocker) => !RingChoices.SpendsBlocker(atk, blocker) && (projected is null
                ? CanSurvive(blocker, atk, atkFirstStrike) : projected[blocker].HasValue)
                && !WatchedDamageValue.DestroysAfterDamage(atk, blocker, BlockKeywordForecast.ForPair(atk, blocker).AttackDamage(atk));

            // 1. Deathtouch blocker (any toughness ≥ 1) profitably kills any
            //    attacker, except when first-strike would kill the blocker
            //    before its damage applies.
            var dtBlocker = able
                .Where(b => BlockHit(b, atk) > 0 && CombatAbilities.HasDeathtouch(b))
                .Where(b => wantsItDead && (!atkFirstStrike
                    || Majik.Core.Combat.CombatAbilities.HasFirstStrike(b)
                    || Survives(b)))
                .OrderBy(CombatLoss)            // sacrifice cheapest deathtoucher
                .FirstOrDefault();

            // 2. Safe block that ALSO kills attacker — survives + kills.
            //    First-strike asymmetry: attacker FS without our FS kills
            //    blocker before its damage applies (blocker doesn't kill).
            var safeKill = able
                .Where(b => wantsItDead && Survives(b) && CanKill(b, atk, atkDeathtouch))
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
                if (!atkTrample) incomingPoison -= hit.Poison;
                continue;
            }
            if (safeKill != null && !atkMenace)
            {
                assignments.Add(new BlockerDeclaration(safeKill, atk));
                available.Remove(safeKill);
                if (!atkTrample) incomingPoison -= hit.Poison;
                continue;
            }

            // 3. Profitable trade after the value each creature returns when it dies.
            var trade = able
                .Where(b => CanKill(b, atk, atkDeathtouch) && !Survives(b))
                .Where(b => CombatLoss(atk) >= CombatLoss(b))
                .OrderBy(CombatLoss)
                .FirstOrDefault();
            if (trade != null && !atkMenace)
            {
                assignments.Add(new BlockerDeclaration(trade, atk));
                available.Remove(trade);
                if (!atkTrample) incomingPoison -= hit.Poison;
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
                incomingDamage -= DamageStopped(atk, atkTrample, assignments);
                if (!atkTrample) incomingPoison -= hit.Poison;
                lethalIncoming = incomingDamage >= ctx.Self.LifeTotal;
                continue;
            }

            // 5. Safe-but-doesn't-kill — smallest tough that survives.
            var safeChoices = able.Where(b => Survives(b) && (wantsItDead || !CanKill(b, atk, atkDeathtouch)));
            var safe = projected is not null
                ? safeChoices.OrderBy(b => b.GetEffectiveToughness() - projected[b].GetValueOrDefault()).FirstOrDefault()
                : safeChoices.OrderBy(static b => b.GetEffectiveToughness()).FirstOrDefault();
            if (safe != null && !atkMenace)
            {
                assignments.Add(new BlockerDeclaration(safe, atk));
                available.Remove(safe);
                if (!atkTrample) incomingPoison -= hit.Poison;
                continue;
            }

            // 6. Chump if taking the hit would lose or its trigger costs more than the blocker.
            if ((lethalIncoming || watched || lethalHit || hit.Points > CreatureSacrificeActivationPolicy.PointsPerCard) && !atkMenace)
            {
                var chump = lethalIncoming ? able.OrderBy(CombatLoss).FirstOrDefault()
                    : WatchedChump(able, atk, atkTrample, lethalHit, hit.Points) ?? (watched
                        ? able.Where(b => !Survives(b) && DepartureWatchValue.WorthChumping(b, ctx.Self))
                            .OrderBy(CombatLoss).FirstOrDefault()
                        : null);
                if (chump != null)
                {
                    assignments.Add(new BlockerDeclaration(chump, atk));
                    available.Remove(chump);
                    if (hit.Poison > 0 && (!atkTrample
                        || BlockKeywordForecast.BlockerToughness(chump, atk) >= CombatDamageAssignment.EstimateUnblockedDamage(atk)))
                        incomingPoison -= hit.Poison;
                    incomingDamage -= DamageStopped(atk, atkTrample, assignments, chump);
                    lethalIncoming = incomingDamage >= ctx.Self.LifeTotal;
                    continue;
                }
            }
        }

        return new BlockPlan(assignments);

        int DamageStopped(Permanent attacker, bool trample, List<BlockerDeclaration> blocks, Permanent? chump = null)
        {
            if (countsHits)
            {
                var pairs = blocks.Where(block => block.Attacker == attacker).ToArray();
                var hits = CombatExchangeForecast.Play(ctx.Self, [attacker], new BlockPlan(pairs)).Hits;
                return OpenDamage(attacker) - hits.Where(hit => hit.Recipient == ctx.Self).Sum(hit => hit.Amount);
            }

            var power = attacker.CombatDamagePower();
            if (!trample) return power;
            return chump is null ? Math.Min(power, blocks.Where(block => block.Attacker == attacker)
                .Sum(block => block.Blocker.GetEffectiveToughness())) : Math.Max(0, power - chump.GetEffectiveToughness());
        }

        int OpenDamage(Permanent attacker)
        {
            var side = ctx.Combat?.DefenderOf(attacker) ?? ctx.Self;
            if (side != ctx.Self) return 0;
            var hit = StandingDamageForecast.Combat(attacker, null, side, attacker.CombatDamagePower());
            return hit * (CombatAbilities.HasDoubleStrike(attacker) ? 2 : 1);
        }
    }

    private static Permanent? WatchedChump(List<Permanent> able, Permanent attacker, bool trample, bool lethal, int points) =>
        able.Where(blocker => (!trample
                || BlockKeywordForecast.BlockerToughness(blocker, attacker) >= CombatDamageAssignment.EstimateUnblockedDamage(attacker))
            && (lethal || points > CreatureSacrificeActivationPolicy.PointsPerCard + CombatLoss(blocker)))
            .MinBy(CombatLoss);

    private static Dictionary<Permanent, CombatHitBlockValue.Cost> WatchedHits(GameContext ctx, List<Permanent> attackers) =>
        CombatHitBlockValue.Unblocked(ctx.Self, attackers.FindAll(attacker => ctx.Combat?.DefenderOf(attacker) is not Permanent));

    private static List<Permanent> RankWatchedAttackers(List<Permanent> attackers,
        Dictionary<Permanent, CombatHitBlockValue.Cost> hits) => attackers
            .OrderByDescending(attacker => hits.GetValueOrDefault(attacker).Poison)
            .ThenByDescending(attacker => ThreatScore(attacker) + hits.GetValueOrDefault(attacker).Points)
            .ThenByDescending(Cmc).ToList();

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

    private static bool StrikesFirst(Permanent creature) =>
        CombatAbilities.HasFirstStrike(creature) || CombatAbilities.HasDoubleStrike(creature);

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
    internal static bool CanSurvive(Permanent blocker, Permanent attacker, bool attackerFirstStrike)
    {
        var duel = BlockKeywordForecast.ForPair(attacker, blocker);
        var toughness = duel.BlockToughness(blocker);
        if (toughness <= 0) return false;
        if (Majik.Core.Combat.CombatAbilities.HasIndestructible(blocker)) return true;
        var attackDamage = duel.AttackDamage(attacker);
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
    internal static bool CanKill(Permanent blocker, Permanent attacker, bool attackerDeathtouch)
    {
        if (Majik.Core.Combat.CombatAbilities.HasIndestructible(attacker)) return false;

        var duel = BlockKeywordForecast.ForPair(attacker, blocker);
        var atkFirstStrike = duel.Attacker.FirstStrike || Majik.Core.Combat.CombatAbilities.HasFirstStrike(attacker)
                              || Majik.Core.Combat.CombatAbilities.HasDoubleStrike(attacker);
        var blockerFirstStrike = duel.Blocker.FirstStrike || Majik.Core.Combat.CombatAbilities.HasFirstStrike(blocker)
                                  || Majik.Core.Combat.CombatAbilities.HasDoubleStrike(blocker);
        if (atkFirstStrike && !blockerFirstStrike)
        {
            // Attacker damages blocker first; if lethal, blocker never deals damage.
            var attackDamage = duel.AttackDamage(attacker);
            var atkDealsLethal = attackDamage > 0 && (attackerDeathtouch || CombatAbilities.HasDeathtouch(attacker))
                || attackDamage >= duel.BlockToughness(blocker);
            if (atkDealsLethal && !Majik.Core.Combat.CombatAbilities.HasIndestructible(blocker)
                || WatchedDamageValue.DestroysAfterDamage(attacker, blocker, attackDamage)) return false;
        }

        var blockDamage = duel.BlockDamage(blocker);
        return blockDamage > 0 && (CombatAbilities.HasDeathtouch(blocker)
            || blockDamage >= duel.AttackToughness(attacker)
            || WatchedDamageValue.DestroysAfterDamage(blocker, attacker, blockDamage));
    }

    private static int BlockHit(Permanent blocker, Permanent attacker) =>
        BlockKeywordForecast.BlockerDamage(blocker, attacker);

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
        var printedChanges = BlockKeywordForecast.HasPrintedChanges(atk);
        var combinedDamage = 0;
        foreach (var b in pool)
        {
            picked.Add(b);
            if (!printedChanges) combinedDamage += BlockKeywordForecast.BlockerDamage(b, atk);
            if (picked.Count < minSize) continue;
            var kills = printedChanges ? BlockKeywordForecast.GangKills(atk, picked)
                : combinedDamage >= (long)atk.GetEffectiveToughness() + BlockKeywordForecast.RampageBonus(atk, picked.Count);
            if (kills) return picked;
        }
        return null;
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
            : TopSelection.TryTakeAway(ctx, candidates, optional, out var taken) ? taken
            : BattlefieldTopSelection.TryPickOne(ctx, candidates, optional, out var entrant) ? entrant
            : ctx?.LibraryDistribution?.ToHandFromTop == true
            ? BotPolicies.TopSelection.Pick(ctx.Self, candidates)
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
        if (ctx?.LibraryDistribution is { ToTimedExile: true } timed)
            return Task.FromResult(BotPolicies.TopSelection.PickTimedExile(ctx.Self, eligible, timed));
        if (ctx?.LibraryDistribution is { FromMill: true } or { ToHandFromTop: true })
            return Task.FromResult(BotPolicies.MillHandPolicy.Pick(ctx, eligible));
        if (BattlefieldTopSelection.TryPickOne(ctx, eligible, optional, out var entrant))
            return Task.FromResult(entrant);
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
        if (BotPolicies.TopSelection.Choose(ctx, req) is { } top) return Task.FromResult(top);
        if (SpellCopyPolicy.ChooseDemonstrateOpponent(ctx, req) is { } recipient) return Task.FromResult(recipient);
        if (ManaColorChoicePolicy.Choose(ctx, req) is { } mana) return Task.FromResult(mana);
        if (OutsideCardPolicy.Choose(req) is { } outside) return Task.FromResult(outside);
        if (TopSelection.OrderTop(ctx?.Self, req) is { } order) return Task.FromResult(order);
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
        if (ctx is not null && AttackingTokenPolicy.ChooseDefender(ctx, req) is { } entryDefender)
            return Task.FromResult(entryDefender);
        if (AttackReselectionPolicy.TryChoose(ctx, req, out var reselected))
            return Task.FromResult(reselected);
        // What a tap cost taps: the policy shared by both bots.
        if (req.Legends is { } legends)
            return Task.FromResult(legends.RankedAnswer());
        if (TapCostPolicy.TryChoose(ctx, req, out var tapAnswer))
            return Task.FromResult(tapAnswer);
        // A card discarded as a cost: the policy shared by both bots.
        if (DiscardCostPolicy.TryChoose(req, out var discardAnswer, ctx))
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
            if (req.Intent == BotIntent.LibraryReorder && ctx is not null)
                return Task.FromResult<IReadOnlyList<object>>(TopSelection.ShouldShuffle(ctx.Self, candidates.FirstOrDefault() as ICard)
                    ? [candidates[0]] : []);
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
        if (intent.HasAny(BotIntent.LoseLife | BotIntent.DiscardCost | BotIntent.BenefitsOpponent | BotIntent.NoBenefit))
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

    public void NotifyCastUnavailable(string reason) { }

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
