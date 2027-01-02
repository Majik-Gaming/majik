using Majik.Bot.Diagnostics;
using Majik.Bot.Evaluation;
using Majik.Bot.Search;
using Majik.Bot.Strategies;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Bot.Heuristic;

/// <summary>
/// Picks a priority action by enumerating legal options and scoring each
/// via a BoardEval-delta projection. Mirrors the EV-search style used in
/// <see cref="Majik.Bot.Combat.CombatSearch"/>: enumerate candidates,
/// score each against the same archetype weights, take the argmax. Falls
/// back to Pass when no candidate beats the current eval.
/// </summary>
public class PriorityPolicy
{
    protected readonly ArchetypeWeights _weights;
    private readonly IBotDecisionSink _sink;
    private readonly Majik.Core.Diagnostics.VanillaShellTracker? _vanillaTracker;
    private readonly IDeckStrategy? _deck;

    /// <summary>Tracks activated-ability IDs we've already fired this turn so
    /// the priority pump doesn't infinite-loop on the same activation. Reset
    /// on turn boundary.</summary>
    private readonly HashSet<Guid> _abilityFiredThisTurn = new();
    private int _abilityMemoTurn = -1;
    private Guid? _lastAbilityProposed;
    private readonly Majik.Core.Players.Agents.StationRepeat _station = new();

    /// <summary>CR 305.2 — at most one land per turn. Same anti-spin memo as
    /// the activated-ability one above: once we've proposed a land this turn
    /// we stop offering it, so a rejected/committed land can't have us
    /// re-propose it every priority round. Reset on turn boundary.</summary>
    private bool _landProposedThisTurn;
    private bool _lastWasLandProposal;

    /// <summary>
    /// Fix 1 — anti-spin memo for spell casts. Tracks InstanceIds of cards
    /// we proposed to cast this turn. When a proposed cast silently fails
    /// (mana payment rejected → card rotated back to hand), re-proposing the
    /// same card each priority round spins the loop to the 500-action cap.
    ///
    /// Suppression check: if the card's InstanceId is in this set AND the card
    /// is still in hand (the previous cast didn't actually move it), skip it.
    /// A SUCCESSFUL cast removes the card from hand, so that card's InstanceId
    /// naturally clears from consideration (it's no longer in hand).
    ///
    /// Reset on turn boundary alongside the activated-ability memo.
    /// </summary>
    private readonly Dictionary<Guid, ObjectRef> _castProposedThisTurn = new();
    private ObjectRef? _lastCastProposed;

    /// <summary>CR 606.3 — loyalty abilities are once-per-turn-per-walker.
    /// The engine's LoyaltyAbilityActivatedThisTurn flag stops the enumerator
    /// re-offering after a successful activation, but a proposal the dispatcher
    /// rejected (raced out of the sorcery window) could otherwise re-spin. Memo
    /// the planeswalker InstanceIds we've proposed a loyalty activation for this
    /// turn. Reset on turn boundary alongside the other memos.</summary>
    private readonly HashSet<Guid> _loyaltyProposedThisTurn = new();
    private Guid? _lastLoyaltyProposed;

    public PriorityPolicy(ArchetypeWeights weights)
        : this(weights, NullBotDecisionSink.Instance, vanillaTracker: null, deck: null) { }

    public PriorityPolicy(ArchetypeWeights weights, IBotDecisionSink sink)
        : this(weights, sink, vanillaTracker: null, deck: null) { }

    public PriorityPolicy(
        ArchetypeWeights weights,
        IBotDecisionSink sink,
        Majik.Core.Diagnostics.VanillaShellTracker? vanillaTracker)
        : this(weights, sink, vanillaTracker, deck: null) { }

    /// <summary>
    /// Full-param constructor (sink + vanillaTracker + deck). Used by
    /// <see cref="HeuristicStrategy"/> to thread the resolved deck strategy.
    /// <paramref name="deck"/> null → unchanged behavior.
    /// </summary>
    public PriorityPolicy(
        ArchetypeWeights weights,
        IBotDecisionSink sink,
        Majik.Core.Diagnostics.VanillaShellTracker? vanillaTracker,
        IDeckStrategy? deck)
    {
        _weights = weights;
        _sink = sink ?? NullBotDecisionSink.Instance;
        _vanillaTracker = vanillaTracker;
        _deck = deck;
    }

    /// <summary>
    /// Two-param constructor for callers that only need weights + deck.
    /// Null deck → unchanged behavior.
    /// </summary>
    public PriorityPolicy(
        ArchetypeWeights weights,
        IDeckStrategy? deck)
        : this(weights, NullBotDecisionSink.Instance, vanillaTracker: null, deck: deck) { }

    public virtual PriorityAction Pick(GameContext ctx, Player self)
    {
        // Turn-boundary reset for the activated-ability, land-drop, and cast memos.
        if (ctx.TurnNumber != _abilityMemoTurn)
        {
            _abilityFiredThisTurn.Clear();
            _lastAbilityProposed = null;
            _landProposedThisTurn = false;
            _lastWasLandProposal = false;
            _castProposedThisTurn.Clear();
            _lastCastProposed = null;
            _loyaltyProposedThisTurn.Clear();
            _lastLoyaltyProposed = null;
            _abilityMemoTurn = ctx.TurnNumber;
        }
        // If our previous proposal hasn't left the activation stream (e.g.
        // dispatcher rejected it or it resolved silently), mark it fired so
        // we don't re-propose. The engine's PriorityLoop only calls us after
        // the action committed, so the conservative path is to flag whichever
        // we last suggested.
        if (_lastAbilityProposed is Guid prev)
        {
            _abilityFiredThisTurn.Add(prev);
            _lastAbilityProposed = null;
        }
        // Same conservative posture for the land drop: if we proposed a land
        // last time and we're being asked again, the drop is spent (or was
        // rejected) — don't offer it again this turn.
        if (_lastWasLandProposal)
        {
            _landProposedThisTurn = true;
            _lastWasLandProposal = false;
        }
        // Fix 1 — conservative posture for spell casts. If we proposed a cast
        // last time and we're being asked again, remember the object we
        // proposed. EnumerateCandidates suppresses it only while it is in hand
        // or has not moved (the cast silently failed / was rotated back), so a
        // successful cast clears the suppression by itself.
        if (_lastCastProposed is { } prevCast)
        {
            _castProposedThisTurn[prevCast.CardId] = prevCast;
            _lastCastProposed = null;
        }
        // Same conservative posture for loyalty abilities: if we proposed a
        // loyalty activation last time and we're being asked again, mark that
        // walker as already-proposed so EnumerateCandidates suppresses it.
        if (_lastLoyaltyProposed is Guid prevLoyalty)
        {
            _loyaltyProposedThisTurn.Add(prevLoyalty);
            _lastLoyaltyProposed = null;
        }

        var current = BoardEval.Score(ctx, self, _weights, _deck);

        PriorityAction best = PriorityAction.Pass;
        double bestScore = current;

        // Collect candidates so we can emit alternatives, not just the winner.
        // Materializing the enumerator is cheap — main-phase candidate set is
        // typically <20 items even on huge boards.
        var candidates = new List<(PriorityAction action, double projected, string label)>();
        candidates.Add((PriorityAction.Pass, current, "Pass"));
        foreach (var (action, projected) in EnumerateCandidates(ctx, self, current))
        {
            candidates.Add((action, projected, LabelFor(action)));
            if (projected > bestScore)
            {
                bestScore = projected;
                best = action;
            }
        }

        // A creature the land drop would spoil is cast while the land is still in hand (CR 603.4, 704.5f).
        if (LandPlayPreference.CardIn(best) is { } leaving)
        {
            var firstScore = current;
            foreach (var (action, projected, _) in candidates)
            {
                if (projected <= firstScore || action is not PriorityAction.CastSpell cast || LandPlayPreference.CardIn(cast) is not null
                    || !EntrySizePolicy.NeedsTheLandInHand(cast.Card, leaving, self)) continue;
                (best, bestScore, firstScore) = (action, projected, projected);
            }
        }

        // CR 603.7: each action is scored alone, but a copy of the next cast has to be set up before the cast it is for.
        if (best is PriorityAction.CastSpell { Card: var copyFollowUp } && LandPlayPreference.CardIn(best) is null)
        {
            foreach (var (action, _, _) in candidates)
            {
                if (action is not PriorityAction.ActivateAbility { Ability: var setup }
                    || !SpellCopyPolicy.IsNextCastCopyActivation(setup)
                    || !CastJudge.WorthActivatingNextCastCopy(setup, ctx, copyFollowUp)) continue;
                best = action;
                break;
            }
        }

        if (best is PriorityAction.CastSpell followUp && LandPlayPreference.CardIn(best) is null)
        {
            foreach (var (action, projected, _) in candidates)
            {
                if (!CastSetup.Any(ClientBotPolicies.CastSetupList.Client, ctx, action, followUp)
                    && !CastJudge.SetsUpTurnWatcher(ctx, action, followUp)) continue;
                best = action;
                bestScore = projected;
                break;
            }
        }

        // CR 702.29a: a shield that saves something now is cast, not cycled.
        if (best is PriorityAction.ActivateAbility { Ability: ActivatedAbility { Definition: CyclingDef, Source: Card shield } }
            && shield.Definition is { Faces: [{ Spell.Effect: { } prevents }, ..] } && prevents.IncludesTurnDamagePrevention())
        {
            foreach (var (action, projected, _) in candidates)
            {
                if (action is not PriorityAction.CastSpell cast || !ReferenceEquals(cast.Card, shield)) continue;
                best = action;
                bestScore = projected;
                break;
            }
        }

        if (best is PriorityAction.ActivateAbility act)
        {
            _lastAbilityProposed = act.Ability.Id;
            _station.Proposed(act.Ability, self);
        }
        else if (LandPlayPreference.CardIn(best) is not null)
        {
            _lastWasLandProposal = true;
        }
        else if (best is PriorityAction.ActivateLoyaltyAbility la
            && la.Ability.Source is ICard pwCard)
        {
            _lastLoyaltyProposed = pwCard.InstanceId;
        }
        else if (best is PriorityAction.CastSpell cs)
        {
            // Fix 1 — record that we proposed this card's cast. On the NEXT
            // Pick() call the "commit" block above will add it to
            // _castProposedThisTurn, and EnumerateCandidates will suppress
            // re-proposal while the card remains in hand or has not moved.
            _lastCastProposed = (cs.Card as Card)?.Ref;
        }

        EmitDecision(ctx, self, best, bestScore, candidates);
        return best;
    }

    private void EmitDecision(
        GameContext ctx, Player self,
        PriorityAction chosen, double chosenScore,
        List<(PriorityAction action, double projected, string label)> candidates)
    {
        if (ReferenceEquals(_sink, NullBotDecisionSink.Instance)) return;

        var chosenLabel = LabelFor(chosen);
        var alts = candidates
            .Where(c => !ReferenceEquals(c.action, chosen) && c.label != chosenLabel)
            .OrderByDescending(c => c.projected)
            .Take(3)
            .Select(c => new BotDecisionAlternative(c.label, c.projected))
            .ToList();

        var manaAvailable = UntappedManaSources(self);
        var handSize = self.Zones.Hand.GetCards().Count();
        var ctxFlags = new Dictionary<string, string>
        {
            ["turn"] = ctx.TurnNumber.ToString(),
            ["phase"] = ctx.CurrentPhase?.ToString() ?? "null",
            ["activeIsSelf"] = (ctx.ActivePlayer == self).ToString(),
            ["life"] = self.LifeTotal.ToString(),
            ["hand"] = handSize.ToString(),
            ["manaAvailable"] = manaAvailable.ToString(),
            ["stackSize"] = ctx.Stack.Count.ToString(),
        };
        if (manaAvailable == 0 && handSize > 0
            && self.Zones.Hand.GetCards().Any(c => c is not Land))
        {
            ctxFlags["manaScrew"] = "true";
        }

        try
        {
            _sink.Record(new BotDecision(
                DecisionType: "Priority",
                Chosen: chosenLabel,
                ChosenScore: chosenScore,
                Alternatives: alts,
                Context: ctxFlags));
        }
        catch { /* observer fault must not abort engine */ }
    }

    private static string LabelFor(PriorityAction action) => action switch
    {
        PriorityAction.PassAction _ => "Pass",
        PriorityAction.PlayLand pl => $"PlayLand:{pl.Land.Name}",
        PriorityAction.CastSpell cs => $"CastSpell:{cs.Card.Name}",
        PriorityAction.ActivateAbility aa => $"Activate:{(aa.Ability.Source is ICard c ? c.Name : "?")}",
        // Not the permanent's name: it is face down.
        PriorityAction.TurnFaceUp => "TurnFaceUp",
        PriorityAction.ActivateLoyaltyAbility la =>
            $"Loyalty:{(la.Ability.Source is ICard lc ? lc.Name : "?")}{la.Ability.Description}",
        _ => action.GetType().Name,
    };

    /// <summary>
    /// Enumerate legal main-phase priority actions paired with the projected
    /// post-action BoardEval score. Legality is delegated to
    /// <see cref="LegalActionEnumerator.ForPriority"/> (single source of
    /// truth shared with the bot search). Policy-level state filters
    /// (<see cref="_landProposedThisTurn"/>, <see cref="_abilityFiredThisTurn"/>)
    /// are applied here to prevent re-proposal spin loops; the resulting
    /// filtered set is then scored via <see cref="ProjectAction"/>.
    ///
    /// <para>
    /// Projection is a closed-form delta over the same components
    /// <see cref="BoardEval"/> sums — no engine mutation. Sorcery-speed
    /// actions (PlayLand / non-Instant CastSpell) are gated on CR 116.2a
    /// (active player, Main, empty stack). PlayLand is also gated on CR 305.2
    /// (one land per turn) — approximated here by "no land already entered
    /// this turn", which the bot tracks indirectly via the engine's land-drop
    /// check; v1 just offers the action and lets the engine reject if illegal.
    /// </para>
    /// </summary>
    private IEnumerable<(PriorityAction action, double projected)>
        EnumerateCandidates(GameContext ctx, Player self, double current)
    {
        // Delegate legality enumeration to the shared enumerator (spec §10.3).
        // LegalActionEnumerator.ForPriority always includes Pass; we skip it
        // here because Pick() adds Pass unconditionally as the baseline.
        foreach (var action in LegalActionEnumerator.ForPriority(ctx, self))
        {
            if (action is PriorityAction.PassAction) continue;

            // Policy-level anti-spin: suppress re-proposal of a land drop,
            // activated ability, or spell cast that was already proposed this turn.
            if (_landProposedThisTurn && LandPlayPreference.CardIn(action) is not null)
                continue;
            if (action is PriorityAction.ActivateAbility aa
                && _abilityFiredThisTurn.Contains(aa.Ability.Id)
                && !_station.Allows(aa.Ability, self)
                && !Majik.Core.Players.Agents.CreatureSacrificeActivationPolicy.Wins(aa.Ability, self, ctx.AllPlayers)
                && !ActivationCheck.MayRepeat(ClientBotPolicies.ActivationCheckList.Client, aa.Ability))
                continue;
            // Fix 1 — suppress re-proposing a CastSpell that failed this turn:
            // its card is still in hand, or (a cast from a graveyard, library
            // or exile, #4946) is still the same object where it was. A cast
            // that succeeded moved the card, which makes it a new object (CR
            // 400.7).
            if (action is PriorityAction.CastSpell castAction
                && _castProposedThisTurn.TryGetValue(castAction.Card.InstanceId, out var proposed)
                && (self.Zones.Hand.GetCards().Any(c => c.InstanceId == castAction.Card.InstanceId)
                    || (castAction.Card as Card)?.Ref == proposed))
                continue;
            // CR 606.3 — suppress re-proposing a loyalty ability for a walker
            // we already proposed one for this turn.
            if (action is PriorityAction.ActivateLoyaltyAbility loyaltyAction
                && loyaltyAction.Ability.Source is ICard loyaltyCard
                && _loyaltyProposedThisTurn.Contains(loyaltyCard.InstanceId))
                continue;

            var projected = ProjectAction(action, ctx, self, current);
            yield return (action, projected);
        }
    }

    /// <summary>
    /// Score a single legal action as a projected post-action BoardEval score.
    /// Dispatches to the per-action-type projection helpers.
    /// </summary>
    private double ProjectAction(
        PriorityAction action, GameContext ctx, Player self, double current)
        => action switch
        {
            _ when LandPlayPreference.CardIn(action) is not null =>
                // CR 305.2 — playing a land is a free special action. Credit
                // the mana-source gain without deducting hand size since the
                // card converts into a long-term battlefield asset.
                // The drop is free and comes first: a cast that only what the
                // permanent does would put ahead of it waits, so the land's
                // mana is there to cast it with.
                current + _weights.ManaSources * 1 + _weights.Abilities * _weights.HandSize * PermanentWorth.Most,

            PriorityAction.CastSpell { AlternativeCost: Majik.Core.Costs.SuspendAlternativeCost suspend } cs =>
                current + ProjectSuspendDelta(cs.Card, suspend, self),

            PriorityAction.CastSpell
            {
                AlternativeCost: Majik.Core.Costs.PrintedAlternativeCost
                { Spec.Keyword: Majik.Core.Cards.AlternativePriceKeyword.Evoke } evoke
            } cs =>
                current + ProjectEvokeDelta(cs.Card, evoke, ctx, self),

            PriorityAction.CastSpell half when CastJudge.HasSplitSpellFaces(half.Card) =>
                CastJudge.AsAnnounced(ctx, half, view => ScoreCastSpell(half.Card, half.AlternativeCost, view, self, current)),

            // CR 702.33 — a kicked spell does more; credit the extra mana
            // spent like a bigger spell, so kicking wins when it can be paid.
            PriorityAction.CastSpell cs =>
                ScoreCastSpell(cs.Card, cs.AlternativeCost, ctx, self, current)
                + (cs.AdditionalCosts?.OfType<Majik.Core.Costs.KickerAdditionalCost>()
                    .Sum(k => _weights.Tempo * k.KickerCost.TotalValue) ?? 0)
                + KickerMarginalValue.Bonus(ctx, cs.Card, cs.AdditionalCosts)
                + PaidModeChoice.PriorityBonus(cs.AdditionalCosts),

            PriorityAction.ActivateAbility aa =>
                // CR 602 — activated abilities. Mana abilities are already
                // excluded by LegalActionEnumerator; only non-mana activations
                // reach here.
                current + ActivatedAbilityPolicy.ProjectActivateDelta(
                    aa.Ability, ctx, self, _weights),

            PriorityAction.ActivateLoyaltyAbility la =>
                // CR 606 — planeswalker loyalty abilities.
                current + ActivatedAbilityPolicy.ProjectLoyaltyDelta(
                    la.Ability, ctx, self, _weights),

            // CR 116.2b, 701.40b — turning a manifested or cloaked creature card face up trades the 2/2
            // for its body; worth the mana only when the body is bigger.
            PriorityAction.TurnFaceUp turnUp when SeatCardView.Of(self, turnUp.Permanent).TryGetFace(out var card)
                && card.PowerAndToughness is { } body =>
                current + _weights.BoardPower * (Math.Max(0, body.Power) - 2)
                    + _weights.BoardToughness * (Math.Max(0, body.Toughness) - 2)
                    + (body.Power >= 4 ? _weights.KeyCardInPlay : 0),

            _ => current // conservative: treat unknown action types as neutral
        };

    /// <summary>
    /// Score a CastSpell action. Fires the vanilla-tracker notice (one-shot
    /// WARN + bus event) so the bot's -CMC penalty surfaces in diagnostics,
    /// then delegates to <see cref="ProjectCastDelta"/>.
    /// </summary>
    private double ScoreCastSpell(ICard card, Majik.Core.Costs.IAlternativeCost? alternative, GameContext ctx, Player self, double current)
    {
        if (card.IsVanillaShell)
            _vanillaTracker?.Notice(card, self, "castable-spell enumeration");
        // A draw that wins now is taken before anything else.
        if (Majik.Bot.Search.DrawRule.CastFinishes(ctx, self, card)) return current + 1_000_000;
        var futureValue = _weights.HandSize * FutureCastValue.Total(ClientBotPolicies.FutureCastValueList.Client, ctx, card, client: true);
        if (DiscardWorth.JoinedSpellValue(ctx.SpellDefinitions?.Invoke(card, self), card, ctx) is > 0 and var joinedDiscard)
            futureValue += _weights.HandSize * joinedDiscard / CreatureSacrificeActivationPolicy.PointsPerCard;
        if (TurnCastPrice.ManaOnly(alternative))
        {
            var normal = CostReduction.TotalCost(card, self, ctx.AllPlayers, activePlayer: ctx.ActivePlayer);
            var reduced = CostReduction.TotalCost(card, self, ctx.AllPlayers, alternative, activePlayer: ctx.ActivePlayer);
            futureValue += _weights.Tempo * Math.Max(0, normal.CheapestTotal - reduced.CheapestTotal);
        }
        if (!Majik.Bot.Search.XCastRule.HasX(card)) return current + ProjectCastDelta(card, self, alternative: alternative) + futureValue;
        // #3961 — the X this cast would have is the X the bot chooses
        // (XCastRule), the same rule as its X prompt and its cast offers.
        // Whether casting it now wastes the card (a permanent that does nothing
        // at X = 0, with X = 0 the X it would have) is XCastRule's one
        // decision: scored below passing, so the bot waits for X >= 1.
        if (Majik.Bot.Search.XCastRule.WastesTheCard(ctx, self, card, alternative))
            return current - (Math.Abs(ProjectCastDelta(card, self, alternative: alternative)) + 1);
        var x = Majik.Bot.Search.XCastRule.ChooseX(ctx, self, card, alternative);
        return current + ProjectCastDelta(card, self, x, alternative) + futureValue;
    }

    /// <summary>The change in board value from counters added as the creature enters (CR 614.1c).
    /// Older X creature definitions use the same X the bot announces.</summary>
    private double BodyFromEntryCounters(ICard card, Player controller, int x, IAlternativeCost? alternative)
    {
        if (CastJudge.EntryCounterGrowth(card, controller, x,
                // CR 702.62a: the cast from exile pays no mana; the suspend cost isn't a cast's.
                () => alternative is SuspendAlternativeCost ? 0 : Majik.Bot.Search.PayableColors.Count(controller, card, x),
                () => alternative is SuspendAlternativeCost ? 0 : CostReduction.TotalCost(card, controller, controller.Game?.Players, alternative, xValue: x).CheapestTotal) is { } growth)
            return (_weights.BoardPower + _weights.BoardToughness) * growth
                + (card is Creature { Power: < 4 } body && body.Power + growth >= 4 ? _weights.KeyCardInPlay : 0);
        if (card is not Creature { Toughness: <= 0 } || x <= 0) return 0;
        return (_weights.BoardPower + _weights.BoardToughness) * x + (x >= 4 ? _weights.KeyCardInPlay : 0);
    }

    /// <summary>
    /// CR 702.62a — suspending a card: it is cast for free when its last time
    /// counter is removed, so the delta is what that cast is worth, halved for
    /// the wait. A card with no mana cost (Living End, Lotus Bloom) can be
    /// played only this way: keeping it in hand is worth nothing, so leaving
    /// hand costs nothing, and its size is read from the suspend cost plus the
    /// turns it waits (the printed mana value, 0, says nothing). A card that
    /// can also be cast normally keeps the normal cast ahead whenever that is
    /// affordable, as the normal cast is scored in full.
    /// </summary>
    protected double ProjectSuspendDelta(ICard card, Majik.Core.Costs.SuspendAlternativeCost suspend, Player self)
    {
        var noManaCost = card is Card concrete && string.IsNullOrWhiteSpace(concrete.ManaCost);
        // The cast's own delta, without its hand loss (counted below).
        var later = ProjectCastDelta(card, self, alternative: suspend) + _weights.HandSize;
        if (noManaCost && card is not Permanent)
        {
            later += _weights.Tempo * Math.Max(0, suspend.AlternativeManaCost.TotalValue + suspend.TimeCounters - 1);
        }
        return 0.5 * later - (noManaCost ? 0 : _weights.HandSize);
    }

    /// <summary>
    /// Closed-form delta to <see cref="BoardEval"/> if the given spell
    /// resolves successfully. Approximates resolution outcome without
    /// running the engine — keeps the search cheap. Mirrors the
    /// component weights used by BoardEval so the deltas commute with
    /// the global eval.
    /// </summary>
    protected double ProjectCastDelta(ICard card, Player self, int x = 0, IAlternativeCost? alternative = null)
    {
        // A cast leaves hand → -1 HandSize. A commander cast from the command
        // zone (CR 903.8) does not.
        double delta = card.Zone == ZoneType.Command ? 0 : -_weights.HandSize;

        // Vanilla-shell graceful degrade (see ICard.IsVanillaShell). The
        // engine doesn't enforce the printed rules text; casting it is a
        // mana + card loss for no observable effect beyond a zone change
        // for permanents. Apply a penalty equal to the CMC so the bot
        // strongly prefers any implemented alternative — but doesn't
        // refuse outright (a future per-card EV override can boost the
        // score for cards with a known good fallback, e.g. a vanilla
        // creature shell where the body alone is worth casting).
        //
        // Vanilla creatures (P/T body is fully enforced) still score
        // their body via the BoardPower/Toughness terms below; the net
        // delta is body − cmc, which mirrors "would I pay X mana for an
        // N/N vanilla?" sanity. Sorceries / instants without an effect
        // sink below 0 — bot defaults to Pass over casting them.
        if (card.IsVanillaShell)
        {
            delta -= ApproxCmc(card);
        }

        // CR 707.5: the received values are the body and abilities this spell puts on the battlefield.
        if (CopyActivationPolicy.ProjectEntry(card, self, x, alternative) is { } copy)
            return delta + _weights.BoardPower * Math.Max(0, copy.Power)
                + _weights.BoardToughness * (Math.Max(0, copy.Toughness) + copy.Loyalty)
                + _weights.Abilities * _weights.HandSize * Math.Min(PermanentWorth.Most, copy.Abilities)
                + (copy.Power >= 4 ? _weights.KeyCardInPlay : 0);

        // What the permanent does, not only its size.
        delta += _weights.Abilities * _weights.HandSize * PermanentWorth.Of(card, self);

        switch (card)
        {
            case Creature crt:
                // The size it enters with, for one that counts it (CR 604.3, 614.12).
                var (power, toughness) = EntrySizePolicy.SizeAsItEnters(crt, self) ?? (crt.Power, crt.Toughness);
                delta += _weights.BoardPower * Math.Max(0, power);
                delta += _weights.BoardToughness * Math.Max(0, toughness);
                // Big creatures count as a "key card" payoff.
                if (power >= 4) delta += _weights.KeyCardInPlay;
                break;
            case Permanent _:
                // Artifact / Enchantment / Planeswalker — broadly board-positive.
                // Without effect simulation, treat as a small tempo + key-card bump.
                delta += _weights.Tempo * 0.5;
                delta += _weights.KeyCardInPlay * 0.25;
                break;
            default:
                // Instant / Sorcery — one-shot. We can't simulate the effect
                // here, so credit a small tempo bonus weighted by CMC (bigger
                // spell ≈ bigger effect) and nothing else. Burn archetype's
                // LifeDelta-heavy weights still let burn spells fight for the
                // pick via their Tempo contribution.
                delta += _weights.Tempo * Math.Max(1, ApproxCmc(card));
                break;
        }

        return delta + BodyFromEntryCounters(card, self, x, alternative);
    }

    /// <summary>
    /// CR 702.74a — an evoked creature is sacrificed as it enters, so only its
    /// enters-the-battlefield effect is worth anything; no body is credited.
    /// The card leaves hand, and an evoke that exiles a card costs a second
    /// card. The effect is credited like a one-shot spell (its mana value in
    /// tempo), and only when it finds something worth doing now
    /// (<c>HoldPaidPrice.EntryPays</c>). Otherwise evoking scores below passing.
    /// </summary>
    private double ProjectEvokeDelta(
        ICard card, Majik.Core.Costs.PrintedAlternativeCost evoke, GameContext ctx, Player self)
    {
        double delta = -_weights.HandSize * (evoke.NamedCard is null ? 1 : 2);
        if (Majik.Core.Players.Agents.BotPolicies.HoldPaidPrice.EntryPays(ctx, card))
            delta += _weights.Tempo * Math.Max(1, ApproxCmc(card));
        return delta;
    }

    /// <summary>Converted mana cost via the engine's parser. Matches the
    /// convention used by <see cref="Majik.Bot.Heuristic.MulliganPolicy"/>
    /// and <see cref="Majik.Core.Players.Agents.HeuristicBotAgent"/>.</summary>
    protected static int ApproxCmc(ICard card)
        => ManaCost.Parse(card.ManaCost ?? string.Empty).TotalValue;

    /// <summary>Total mana available now: floating pool + untapped mana-source
    /// permanents (lands, dorks, rocks, Treasures). Delegates to the shared
    /// <see cref="LegalActionEnumerator.UntappedManaSources"/> so both the
    /// heuristic policy and the MCTS enumerator use the same count.</summary>
    private static int UntappedManaSources(Player self)
        => LegalActionEnumerator.UntappedManaSources(self);

}
