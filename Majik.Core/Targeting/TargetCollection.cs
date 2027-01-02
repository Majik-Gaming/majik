using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.Players.Agents;

namespace Majik.Core.Targeting;

/// <summary>
/// PLAN 01 (Slice E) — the single target-collection pipeline shared by the
/// spell-cast, activated-ability, and triggered-ability paths (CR 601.2c /
/// 602.2b / 603.3). For each <see cref="TargetRequest"/> in declaration order
/// it: evaluates each request's <see cref="TargetRequest.Spec"/> against
/// the live <see cref="GameContext"/>, swaps the merged pool in via
/// <see cref="TargetRequest.WithCandidates"/> and asks a
/// <see cref="Majik.Core.Decisions.ChooseTargets"/> decision, which judges the
/// answer (#4611).
///
/// <para>
/// Before this helper, the loop was copy-pasted three times
/// (<c>SpellCastFlow.CollectTargetsAsync</c>,
/// <c>ActivationPipeline</c>,
/// <c>TriggerManager.PutPendingTriggersOnStackAsync</c>) with subtly different
/// edges (min-cardinality throw only on the spell path; null-agent guard only
/// on the trigger path). Those edges are preserved here via the
/// <paramref name="throwOnInsufficient"/> flag and the nullable
/// <paramref name="agent"/>.
/// </para>
/// </summary>
public static class TargetCollection
{
    /// <summary>
    /// CR 601.2c — keep candidates of request <paramref name="index"/> that leave enough legal targets
    /// for later requests linked by <see cref="TargetRequest.DistinctFromRequest"/> or
    /// <see cref="TargetRequest.ControlledByRequest"/>.
    /// </summary>
    private static IReadOnlyList<object> OnlyCompletable(
        IReadOnlyList<object> live, IReadOnlyList<TargetRequest?> requests, int index,
        GameContext ctx, TargetChooser who, LiveTargets? current)
    {
        var dependents = requests
            .Where((r, j) => j > index && r is { MinTargets: > 0 } && r.ControlledByRequest == index)
            .Select(r => (Request: r!, Pool: Candidates(r!.Spec, ctx, who, current)))
            .ToList();
        // CR 601.2c: if every legal pick is needed by a later distinct request, none is available to this one.
        foreach (var later in requests.Skip(index + 1))
        {
            if (later is not { MinTargets: > 0 } || later.DistinctFromRequest != index) continue;
            var pool = Candidates(later.Spec, ctx, who, current);
            if (pool.Count == 0 && later.ReadsItsPhrase && requests[index] is { } first)
                pool = Candidates(later.Spec with { Filter = first.Spec.Filter }, ctx, who, current);
            if (pool.Count == later.MinTargets) live = live.Where(candidate => !pool.Contains(candidate)).ToArray();
        }
        if (dependents.Count == 0) return live;
        var kept = live.Where(c =>
            ControllerNamedBy(c) is { } p
            && dependents.All(d => d.Pool.Count(o => o is Permanent perm
                && ReferenceEquals(perm.Controller ?? perm.Owner, p)) >= d.Request.MinTargets)).ToList();
        return kept.Count == 0 && current is null ? live : kept;
    }

    /// <summary>
    /// Collect targets for the supplied <paramref name="requests"/>.
    /// </summary>
    /// <param name="requests">Declared target requests, in order.</param>
    /// <param name="card">
    /// The source card, used only for the insufficient-targets error message
    /// (may be null on ability / trigger paths that don't carry one).
    /// </param>
    /// <param name="ctx">Live game context for candidate gathering + prompting.</param>
    /// <param name="agent">
    /// The choosing player's agent. When null (no agent registered for the
    /// controller — trigger path), every request resolves to an empty pick.
    /// </param>
    /// <param name="throwOnInsufficient">
    /// When true (casts, CR 601.2c, and activations, CR 602.2b) an agent that
    /// returns fewer than <see cref="TargetRequest.MinTargets"/> picks, or an
    /// illegal one, makes the action illegal: the method throws, and the caller
    /// reverses the action. When false (triggers, CR 603.3d) an answer that is
    /// not allowed is asked again, then completed from the pool
    /// (<see cref="Majik.Core.Decisions.ChooseTargets"/>).
    /// </param>
    /// <param name="labelSource">The source named on the prompt label
    /// ("Goblin Bombardment: any target"); legality reads the request's own
    /// description.</param>
    /// <param name="verb">"cast" or "activate", for the reversal message.</param>
    /// <param name="chooser">The player choosing (the caster, activator or
    /// trigger controller); defaults to <see cref="GameContext.Self"/>.</param>
    /// <param name="legalCounts">When given, receives each request's number of
    /// legal candidates, or -1 when its pool can't be known (CR 603.3d: a
    /// trigger with a required target and no legal choice is removed). On the
    /// trigger path a request that can't be met is not prompted.</param>
    /// <param name="requirementOffset">#4349 — the position of the first of
    /// <paramref name="requests"/> among all the target requirements being
    /// chosen, when a caller collects them a few at a time (a modal spell's
    /// chosen modes).</param>
    /// <param name="requirementTotal">#4349 — how many target requirements are
    /// being chosen in all; defaults to <paramref name="requests"/>' count. Both
    /// land on the prompted request's <see cref="TargetRequest.RequirementIndex"/>
    /// and <see cref="TargetRequest.RequirementCount"/>.</param>
    public static async Task<List<IReadOnlyList<object>>> CollectAsync(
        IReadOnlyList<TargetRequest> requests,
        ICard? card,
        GameContext ctx,
        IPlayerAgent? agent,
        bool throwOnInsufficient = false,
        CancellationToken ct = default,
        Action<IReadOnlyList<IReadOnlyList<object>>>? onSlotChosen = null,
        object? labelSource = null,
        string verb = "cast",
        Majik.Core.Players.Player? chooser = null,
        List<int>? legalCounts = null,
        int requirementOffset = 0,
        int? requirementTotal = null,
        Majik.Core.Players.Player? thatPlayer = null,
        Func<object, bool>? payable = null,
        int? announcedX = null,
        Cards.ObjectRef? sourceObject = null) =>
        (await CollectCoreAsync(requests, card, ctx, agent is null ? null : AgentDecisions.Of(agent),
            offeredOnly: agent?.WantsSynthesizedTargetCandidates == true, throwOnInsufficient, ct, onSlotChosen,
            labelSource, verb, chooser, legalCounts, requirementOffset, requirementTotal, thatPlayer, payable, announcedX, sourceObject).ConfigureAwait(false)).Targets;

    /// <summary><see cref="CollectAsync"/> for card code and what resolves for
    /// it: <paramref name="chooser"/> is asked through
    /// <paramref name="decisions"/>, null when nobody answers for them.</summary>
    internal static async Task<List<IReadOnlyList<object>>> CollectThroughAsync(
        IReadOnlyList<TargetRequest> requests,
        ICard? card,
        GameContext ctx,
        Majik.Core.Decisions.IDecisions? decisions,
        bool throwOnInsufficient,
        CancellationToken ct,
        Majik.Core.Players.Player chooser) =>
        (await CollectCoreAsync(requests, card, ctx, decisions,
            offeredOnly: decisions is not null && Majik.Core.Decisions.OfferedOnly.PicksOnlyFromOffered(decisions, chooser),
            throwOnInsufficient, ct, onSlotChosen: null, labelSource: null, verb: "cast", chooser, legalCounts: null,
            requirementOffset: 0, requirementTotal: null, thatPlayer: null, payable: null, announcedX: null, sourceObject: null).ConfigureAwait(false)).Targets;

    internal static Task<Announcement> AnnounceAsync(
        IReadOnlyList<TargetRequest?> requests, ICard? card, GameContext view, IPlayerAgent? agent,
        Player chooser, CancellationToken ct, string? action = null, object? source = null,
        Action<IReadOnlyList<IReadOnlyList<object>>>? progress = null, Func<object, bool>? payable = null,
        int x = 0, ObjectRef? incarnation = null, Player? thatPlayer = null, int? requirementTotal = null,
        DamageDivisionSpec? division = null, ManaAvailability? pricing = null,
        IReadOnlyList<IReadOnlyList<object>>? prior = null, bool announceDivision = true, int? triggeringSpellManaValue = null,
        Player? defendingPlayer = null, TargetCeilings? ceilings = null, TriggeredAbility? firing = null,
        Game.Casting.TargetPricedCost? prices = null) =>
        CollectCoreAsync(requests, card, view, agent is null ? null : AgentDecisions.Of(agent),
            agent?.WantsSynthesizedTargetCandidates == true, action is not null, ct, progress,
            source, action ?? "trigger", chooser, legalCounts: null, 0, requirementTotal, thatPlayer,
            payable, x, incarnation, announcement: true, division, pricing, prior, announceDivision, triggeringSpellManaValue,
            defendingPlayer, ceilings, firing, prices);

    internal readonly record struct Announcement(
        List<IReadOnlyList<object>> Targets, IReadOnlyList<DamageAllocation>? Division, bool Possible, TargetCeilings? Ceilings = null);

    private static async Task<Announcement> CollectCoreAsync(
        IReadOnlyList<TargetRequest?> requests,
        ICard? card,
        GameContext ctx,
        Majik.Core.Decisions.IDecisions? decisions,
        bool offeredOnly,
        bool throwOnInsufficient,
        CancellationToken ct,
        Action<IReadOnlyList<IReadOnlyList<object>>>? onSlotChosen,
        object? labelSource,
        string verb,
        Majik.Core.Players.Player? chooser,
        List<int>? legalCounts,
        int requirementOffset,
        int? requirementTotal,
        Majik.Core.Players.Player? thatPlayer,
        Func<object, bool>? payable,
        int? announcedX,
        ObjectRef? sourceObject,
        bool announcement = false,
        DamageDivisionSpec? divisionSpec = null,
        ManaAvailability? pricing = null,
        IReadOnlyList<IReadOnlyList<object>>? prior = null,
        bool announceDivision = true,
        int? triggeringSpellManaValue = null,
        Majik.Core.Players.Player? defendingPlayer = null,
        TargetCeilings? ceilings = null,
        TriggeredAbility? firing = null,
        Game.Casting.TargetPricedCost? prices = null)
    {
        var count = requests?.Count ?? 0;
        var collected = prior as List<IReadOnlyList<object>>
            ?? (prior is null ? new(count) : new(prior));
        if (count == 0 && !announcement) return new(collected, null, true);

        // CR 109.5 / 603.3d — "you" and "an opponent" in a request are read
        // for the player choosing. The trigger drain's context is the active
        // player's, so a non-active player's trigger would otherwise offer
        // that player's pool (Seal Away flashed in on the opponent's turn),
        // and the resolution recheck (CR 608.2b) would then reject the pick.
        if (chooser is not null) ctx = ctx.AsSeenBy(chooser);

        var controller = chooser ?? ctx.Self;
        var game = announcement ? AnnouncementGame(controller) : null;
        var boundary = throwOnInsufficient ? DepartureBoundary.Action : DepartureBoundary.Trigger;
        var sourceCard = (card ?? labelSource) as Card;
        var proposedSource = sourceCard?.Ref;
        var who = firing is not null ? TargetChooser.ForTrigger(firing) : new TargetChooser(controller, card ?? labelSource,
            SourceIsSpell: throwOnInsufficient && verb == "cast" && card != null, X: announcedX)
        {
            ThatPlayer = thatPlayer,
            DefendingPlayer = defendingPlayer,
            SourceObject = sourceObject ?? proposedSource,
            TriggeringSpellManaValue = triggeringSpellManaValue,
        };

        if (requests is not null && (ceilings ??= TargetCeilings.Bind(requests, ctx, who)) is { } boundCeilings)
            requests = boundCeilings.Apply(requests);

        IReadOnlyList<DamageAllocation>? division = null;
        LiveTargets? current = null;
        Dictionary<Card, ObjectRef>? fixedCards = null;
        IReadOnlyList<IReadOnlyList<HeldTarget>>? retained = null;
        Dictionary<TargetSpec, ILookup<Guid, object>>? partitions = null;
        var promptIndex = requirementOffset;
        var correctionSlot = -1;
        var possible = true;
        var finished = false;
        var answered = false;
        while (true)
        {
            if (game?.PendingCheckpoint(boundary, answered) is { } point)
            {
                // CR 400.7. Capture the incarnations before the departure can
                // remove an object or immediately return another one.
                var held = HeldTargets.Take(collected).Slots;
                if (retained is not null && retained.Count > held.Count)
                    held = [.. held, .. retained.Skip(held.Count)];
                fixedCards ??= FixedCards(requests!);
                var changed = await game.DrainDeparturesAsync(point, ct).ConfigureAwait(false);
                if (controller.HasLost || game.Players.Count(p => !p.HasLost) < 2)
                    return Abandon(collected, throwOnInsufficient, verb, card, labelSource);
                if (changed && proposedSource is { } origin && throwOnInsufficient
                    && (game.TryGet(origin) is null || verb == "activate" && (sourceCard?.Controller ?? sourceCard?.Owner) != controller))
                    return Abandon(collected, true, verb, card, labelSource);
                if (changed)
                {
                    current = new LiveTargets(game, fixedCards);
                    partitions = null;
                    pricing?.Invalidate();
                    prices?.Invalidate();
                    retained = held;
                    collected = new(count);
                    legalCounts?.Clear();
                    promptIndex = requirementOffset;
                    onSlotChosen?.Invoke([]);
                    possible = true;
                    finished = false;
                }
            }
            if (finished) return new(collected, division, possible, ceilings);
            answered = false;

            var index = collected.Count;
            if (index == count || announcement && !possible)
            {
                if (announceDivision && possible && division is null && decisions is not null
                    && divisionSpec is { TargetSlotIndex: var slot } && slot >= 0 && slot < index
                    && (card ?? labelSource as ICard) is { } source && collected[slot].Count > 0)
                {
                    var total = divisionSpec.TotalFor(controller);
                    if (divisionSpec.AnnouncementAmount is not null && collected[slot].Count > total)
                    {
                        // A departure can change the amount between the two announcements.
                        collected.RemoveRange(slot, collected.Count - slot);
                        retained = null;
                        promptIndex = requirementOffset + slot;
                        correctionSlot = slot;
                        onSlotChosen?.Invoke(collected.ToArray());
                        continue;
                    }
                    try
                    {
                        division = await DamageDivisionDefaults.PromptThroughAsync(decisions, controller, ctx, source,
                            divisionSpec, total, collected[slot], game is not null ? boundary : default, ct)
                            .ConfigureAwait(false);
                        answered = true;
                    }
                    catch (DecisionInterrupted) { continue; }
                }
                if (game is null || !answered) return new(collected, division, possible, ceilings);
                finished = true;
                continue;
            }

            if (requests![index] is not { } req || req.MinTargets == 0 && ceilings?.At(index) == 0)
            {
                // A requirement whose ceiling is zero is announced without a question and keeps its position (CR 601.2c).
                if (requests[index] is not null) promptIndex++;
                collected.Add([]);
                legalCounts?.Add(-1);
                continue;
            }

            // CR 601.2d. Every selected target has to receive at least one damage.
            var dividedSlot = divisionSpec?.TargetSlotIndex == index;
            if (dividedSlot && division is null)
                req = req with { MaxTargets = Math.Min(req.MaxTargets, divisionSpec!.TotalFor(controller)) };

            var spec = req.Spec;
            var live = spec.OpponentSeat is { } seat
                ? CandidatesForSeat(spec, seat, ctx, who, ref partitions)
                : Candidates(spec, ctx, who, current);

            // Empty seats retain their position. In particular a departure must not discard the
            // choices already retained for later surviving seats (CR 800.4a).
            if (spec.OpponentSeat is not null && live.Count == 0 && req.MinTargets == 0)
            {
                collected.Add([]);
                legalCounts?.Add(0);
                promptIndex++;
                onSlotChosen?.Invoke(collected.ToArray());
                continue;
            }
            var ownPoolEmpty = OwnPoolEmpty(req);

            // CR 601.2c — "any other target": the earlier request's picks are
            // not candidates. With no pool of its own, the pool is the earlier
            // request's ("any other target" is any target).
            IReadOnlyList<object> earlier = Array.Empty<object>();
            if (req.DistinctFromRequest is { } other && other >= 0 && other < collected.Count)
            {
                earlier = collected[other];
                if (live.Count == 0 && req.ReadsItsPhrase && requests[other] is { } previousRequest)
                    live = Candidates(spec with { Filter = previousRequest.Spec.Filter }, ctx, who, current);
                live = live.Where(c => !earlier.Contains(c)).ToList();
            }

            // CR 601.2c — "target creature that player controls": only the
            // permanents controlled by the earlier request's pick (a player,
            // or a planeswalker's controller) are candidates.
            if (req.ControlledByRequest is { } by && by >= 0 && by < collected.Count)
            {
                var controllers = collected[by].Select(ControllerNamedBy).Where(p => p != null).ToList();
                live = live.Where(c => c is Permanent perm
                    && controllers.Any(p => ReferenceEquals(perm.Controller ?? perm.Owner, p))).ToList();
            }

            // CR 601.2c (#3900) — a later request that names this pick's
            // controller ("target creature that player controls") needs a legal
            // choice of its own: offer only the picks it can be completed
            // for, so no seat proposes a player who controls no such creature.
            live = OnlyCompletable(live, requests, collected.Count, ctx, who, current);

            // CR 601.2f-h — a total that depends on the first target: only the
            // targets whose total can be paid, while there is one.
            if (collected.Count == 0)
                live = Affordable(live, payable);

            var fightPartners = req.Effect is Definitions.EffectDef.Fight fight
                ? FightPartners(fight, index, requests, collected, ctx, who, current) : null;
            // CR 603.3d. A resolution choice still requires a complete pair when its trigger is announced.
            if (req.Effect is Definitions.EffectDef.Fight { MayFight: true } && fightPartners is { Count: 0 })
                live = [];

            // CR 601.2f-h. What the targets chosen so far leave payable.
            IReadOnlyDictionary<object, int>? manaOf = null;
            var chosen = prices is null ? null : collected.ToArray();
            if (chosen is not null && live.Count > 0)
            {
                manaOf = prices!.Offered(chosen, req, live);
                if (manaOf.Count < live.Count) live = live.Where(manaOf.ContainsKey).ToList();
                if (req.MaxTargets > 1 && prices.Most(chosen, req, live) is var most && most < Math.Min(req.MaxTargets, live.Count))
                {
                    req = req with { MaxTargets = most };
                    if (most == 0) live = [];
                }
            }

            var poolUnknown = live.Count == 0 && ownPoolEmpty
                && TargetCandidateService.Classify(req.Description) == TargetCategory.None;
            var legalCount = poolUnknown ? -1 : req.MinTargets > 1
                ? ChooseTargets.AvailableCount(live, req) : live.Count;
            if (req.SameGraveyard && req.MinTargets > 1)
                live = TargetCandidateService.ByGraveyard(live).Where(group => group.Count() >= req.MinTargets)
                    .SelectMany(group => group).Cast<object>().ToArray();
            var cannotBeMet = req.MaxTargets < req.MinTargets || legalCount >= 0 && legalCount < req.MinTargets;
            if (throwOnInsufficient && offeredOnly && cannotBeMet)
                throw new InvalidOperationException(
                    $"Cannot {verb} {SourceName(card, labelSource)}: target request '{req.Description}' " +
                    $"needs {req.MinTargets} legal target(s); there are {legalCount} ({Rule(verb)}).");

            var promptReq = Prompted(req, live, ownPoolEmpty, labelSource, who);
            if (req.Effect is Definitions.EffectDef.Exile { MayExileSecondInOwnMain: true } && req.DistinctFromRequest.HasValue)
            {
                var note = ctx.IsOwnMainPhase(controller) ? "optional" : "optional, won't be exiled outside your main phase";
                promptReq = promptReq with { Description = $"{promptReq.Description} ({note})" };
            }
            if (spec.OpponentSeat is { } opponent)
                foreach (var player in ctx.AllPlayers)
                    if (player.Id == opponent)
                    {
                        promptReq = promptReq with { Description = $"{promptReq.Description} ({player.Name})" };
                        break;
                    }
            promptReq = promptReq with
            {
                RequirementIndex = promptIndex,
                RequirementCount = requirementTotal ?? count,
                EstimatedDamage = TargetEffect.JoinedSourceDamage(req.Effect, who),
                CandidateMana = manaOf,
                WithinPrice = chosen is null ? null : picks => prices!.Within(chosen, req, live, picks),
            };
            if (index == 1 && requests.Count == 2 && req.Effect is Definitions.EffectDef.RestrictCombat)
                promptReq = promptReq with { EarlierPicks = collected[0] };
            if (requests is [_, { } otherReturn]
                && req.Effect is Definitions.EffectDef.ReturnToOwnersHand { Who: Definitions.Affected.TargetGroup })
                promptReq = promptReq with
                {
                    EarlierPicks = index == 1 ? collected[0] : [],
                    LaterRelated = index == 0
                        ? otherReturn.WithCandidates(Candidates(otherReturn.Spec, ctx, who, current)) : null,
                };
            if (requests.Count == 2 && req.Effect is Definitions.EffectDef.Instructions joined)
                promptReq = promptReq with
                {
                    EarlierPicks = index == 1 ? collected[0] : [],
                    LaterRelated = index == 0 && requests[1] is { } next
                        && (next.DistinctFromRequest == 0 || Players.Agents.JoinedTargetWorth.DamageFromFirstTarget(joined))
                        ? next.WithCandidates(Candidates(next.Spec, ctx, who, current)) : null,
                };
            if (fightPartners is not null && req.Effect is Definitions.EffectDef.Fight scoredFight)
                promptReq = new FightTargetRequest(promptReq, fightPartners, scoredFight.CardsPerDeath);
            if (requests is { } giftRequests && (req.Effect is not null || giftRequests.Count == 2 && sourceCard is not null)
                && BorrowedCreaturePolicy.GiftOf(req.Effect ?? TargetEffect.PrintedEffect(sourceCard!)) is
                    { Recipient: Definitions.Drawers.Target recipientSlot } gift)
            {
                if (index == recipientSlot.Slot)
                    promptReq = new ControlGiftTargetRequest(promptReq,
                        gift.TargetSlot is { } subject && (uint)subject < (uint)giftRequests.Count
                            && giftRequests[subject] is { } subjectRequest
                            ? Candidates(subjectRequest.Spec, ctx, who, current)
                            : BorrowedCreaturePolicy.GiftSubjects(gift, ctx, sourceCard),
                        null, gift.Who is Definitions.Affected.Each);
                else if (index == gift.TargetSlot && recipientSlot.Slot < collected.Count
                    && collected[recipientSlot.Slot] is [Player recipientPlayer])
                    promptReq = new ControlGiftTargetRequest(promptReq, [], recipientPlayer);
            }
            if (firing is not null) promptReq = Players.Agents.ObjectAmountWorth.ForTrigger(firing, promptReq);
            if (who.X is > 0 and var shieldX
                && TargetEffect.PlayerInstruction(ctx, promptReq).Effect
                    is Definitions.EffectDef.PreventDamage { Amount: Definitions.QuantityDef.X })
                promptReq = new Players.Agents.BotPolicies.ShieldTargetRequest(promptReq, shieldX);
            if (Players.Agents.ObjectAmountWorth.IsDamagePair(req.Effect) && requests.Count == 2 && requests[1] is { } recipient)
            {
                var dealer = index == 1 ? collected[0].OfType<Permanent>().FirstOrDefault() : null;
                var recipients = index == 0 ? Candidates(recipient.Spec, ctx, who, current) : [];
                var role = index == 0 ? "deals the damage" : "takes the damage";
                promptReq = new Players.Agents.BotPolicies.ObjectDamageTargetRequest(
                    promptReq with { Description = $"{promptReq.Description} ({role})" }, dealer, recipients,
                    recipient.DistinctFromRequest == 0);
            }
            var question = new ChooseTargets(controller,
                new DecisionContext(DecisionReason.Targets, promptReq.Description)
                {
                    View = ctx,
                    Intent = promptReq.Intent,
                    SourceName = SourceName(card, labelSource),
                },
                promptReq)
            {
                RetryAt = game is not null ? boundary : default,
                RefreshCorrection = correctionSlot == index,
                AnnouncedSlot = index,
                MayBackOut = throwOnInsufficient,
                CanPay = chosen is null ? null : picks => prices!.PayableWith([.. chosen, picks]).HasValue,
                Terms = new TargetTerms(spec, who)
                {
                    PoolUnknown = poolUnknown,
                    Excluded = earlier,
                    OnIllegal = throwOnInsufficient ? OnIllegalTargets.ReverseAction : OnIllegalTargets.AskAgainThenFill,
                    Action = $"{verb} {SourceName(card, labelSource)}",
                    Rule = Rule(verb),
                },
            };

            IReadOnlyList<object> picked = [];
            if (retained is not null && index < retained.Count)
            {
                var previous = retained[index];
                var picks = new List<object>(previous.Count);
                foreach (var target in previous)
                {
                    if (current!.Resolve(target) is { } now) picks.Add(now);
                }
                if (!cannotBeMet && picks.Count == previous.Count && picks.Count >= req.MinTargets
                    && question.Check(picks).IsLegal)
                    picked = picks;
                else
                {
                    retained = null;
                    var hadDivision = division is not null;
                    division = null;
                    if (correctionSlot > index) correctionSlot = -1;
                    if (hadDivision && dividedSlot) continue;
                }
            }

            var kept = retained is not null && index < retained.Count;
            if (!kept && decisions is not null && (throwOnInsufficient || !cannotBeMet)
                && (live.Count > 0 || !offeredOnly))
            {
                try
                {
                    picked = (await decisions.Ask(question, ct).ConfigureAwait(false)).ToList();
                    if (correctionSlot == index) correctionSlot = -1;
                    answered = true;
                }
                catch (DecisionInterrupted interrupted)
                {
                    if (interrupted.DuringCorrection) correctionSlot = index;
                    continue;
                }
            }
            else if (!kept && throwOnInsufficient && req.MinTargets > 0)
            {
                throw new InvalidOperationException(
                    $"Cannot {verb} {SourceName(card, labelSource)}: target request '{req.Description}' " +
                    $"needs {req.MinTargets} and nobody can be asked ({Rule(verb)}).");
            }

            if (!throwOnInsufficient && cannotBeMet) possible = false;
            legalCounts?.Add(legalCount);
            collected.Add(picked);
            if (requirementTotal is null || req.MaxTargets > 0) promptIndex++;
            onSlotChosen?.Invoke(collected.ToArray());
        }
    }

    private static IReadOnlyList<object> CandidatesForSeat(TargetSpec spec, Guid seat, GameContext ctx, TargetChooser who,
        ref Dictionary<TargetSpec, ILookup<Guid, object>>? partitions)
    {
        var unbound = spec with { SeatBinding = null };
        partitions ??= [];
        if (!partitions.TryGetValue(unbound, out var bySeat))
        {
            bySeat = TargetEvaluator.ByController(unbound, ctx, who);
            partitions.Add(unbound, bySeat);
        }
        return [.. bySeat[seat]];
    }

    // CR 724.5, 800.4g-h. A cached route through a different chooser needs
    // the channel's departed-chooser procedure before it can own a retry.
    internal static Game.Game? AnnouncementGame(Player controller) =>
        controller.Game is { Players.Count: > 2 } game
        && ReferenceEquals(game.Services.ControlPlayers.EffectiveDecisionMaker(controller), controller)
            ? game : null;

    private static Announcement Abandon(
        List<IReadOnlyList<object>> collected, bool reverse, string verb, ICard? card, object? source) =>
        reverse ? throw new InvalidOperationException(
            $"Cannot {verb} {SourceName(card, source)}: its player or source has left ({Rule(verb)}, CR 800.4a).")
            : new(collected, null, false);

    private static IReadOnlyList<object> Candidates(
        TargetSpec spec, GameContext view, TargetChooser who, LiveTargets? current)
    {
        if (current is null || spec.Filter is not (ObjectsSelector or CustomSelector))
            return TargetEvaluator.Candidates(spec, view, who, announcement: current is null);
        var pool = current.Filter(TargetEvaluator.Pool(spec, view, who), fixedPool: spec.Filter is ObjectsSelector);
        return TargetEvaluator.Candidates(spec, view, who, announcement: false, pool);
    }

    private static Dictionary<Card, ObjectRef> FixedCards(IReadOnlyList<TargetRequest?> requests)
    {
        var cards = new Dictionary<Card, ObjectRef>();
        foreach (var request in requests)
            if (request?.Spec.Filter is ObjectsSelector fixedPool)
                foreach (var target in fixedPool.Fixed)
                    if (target is Card card) cards.TryAdd(card, card.Ref);
        return cards;
    }

    // Created only after a departure. One walk for fixed/custom offers and
    // the whole prefix, including exact stack entries rather than their sources.
    private sealed class LiveTargets(Game.Game game, Dictionary<Card, ObjectRef> fixedCards)
    {
        private readonly Dictionary<ObjectRef, Card> _cards = game.IndexAnnouncementCards();
        private readonly Dictionary<Guid, IStackObject> _entries = game.Services.Stack.OnStackEntryIds()
            .Zip(game.Services.Stack.OnStack()).ToDictionary(pair => pair.First, pair => pair.Second);
        private readonly HashSet<object> _stackObjects = new(
            game.Services.Stack.OnStack(), ReferenceEqualityComparer.Instance);

        public object? Resolve(HeldTarget target) => target.Object is { } reference
            ? _cards.GetValueOrDefault(reference)
            : Current(target.Chosen, fixedPool: false);

        public IReadOnlyList<object> Filter(IReadOnlyList<object> pool, bool fixedPool)
        {
            var live = new List<object>(pool.Count);
            foreach (var target in pool)
                if (Current(target, fixedPool) is { } kept) live.Add(kept);
            return live;
        }

        private object? Current(object target, bool fixedPool) => target switch
        {
            Player player => !player.HasLost && game.Players.Contains(player) ? player : null,
            Card card => _cards.GetValueOrDefault(fixedPool ? fixedCards.GetValueOrDefault(card, card.Ref) : card.Ref),
            StackEntry entry => _entries.TryGetValue(entry.Id, out var same)
                && ReferenceEquals(entry.Object, same) ? entry : null,
            IStackObject stackObject => _stackObjects.Contains(stackObject) ? stackObject : null,
            _ => target,
        };
    }

    private static string Rule(string verb) => verb == "activate" ? "CR 602.2b" : "CR 601.2c";

    /// <summary>
    /// #3982 — the objects of <paramref name="pool"/> that a spell or ability
    /// controlled by <paramref name="controller"/>, from
    /// <paramref name="source"/>, can target right now (CR 115.4: hexproof,
    /// shroud and protection; <see cref="TargetCandidateService.IsTargetableBy"/>).
    /// The one filter every target prompt's pool passes through; returns
    /// <paramref name="pool"/> itself when nothing is removed.
    /// </summary>
    public static IReadOnlyList<object> TargetableOnly(IReadOnlyList<object> pool, Majik.Core.Players.Player controller, object? source)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(controller);
        return pool.All(o => TargetCandidateService.IsTargetableBy(o, controller, source))
            ? pool
            : pool.Where(o => TargetCandidateService.IsTargetableBy(o, controller, source)).ToList();
    }

    private static IReadOnlyList<object>? FightPartners(Definitions.EffectDef.Fight fight, int slot,
        IReadOnlyList<TargetRequest?> requests, IReadOnlyList<IReadOnlyList<object>> chosen, GameContext context,
        TargetChooser chooser, LiveTargets? current)
    {
        var offset = 0;
        if (requests[slot]?.ModeIndex is { } mode)
        {
            offset = slot;
            while (offset > 0 && requests[offset - 1]?.ModeIndex == mode) offset--;
        }

        var first = offset + fight.First;
        var second = offset + fight.Second;
        if (slot == second && first < chosen.Count) return chosen[first];
        if (slot == first && second >= 0 && second < requests.Count && requests[second] is { } partner)
            return Candidates(partner.Spec, context, chooser, current);
        return null;
    }

    private static string SourceName(ICard? card, object? labelSource) =>
        card?.Name ?? (labelSource as ICard)?.Name ?? "ability";

    /// <summary>
    /// CR 115 — resolve the live candidate pool for a single request: what its
    /// spec's filter picks out. A request that reads its phrase
    /// (<see cref="Players.Agents.TargetRequest.ReadsItsPhrase"/>) is read
    /// from the game only when <paramref name="synthesizeWhenEmpty"/> is true; the collection
    /// pipeline always asks for it, marking the pool
    /// <see cref="TargetRequest.CandidatesSynthesized"/> so a bot keeps its
    /// label defaults within it (#3667).
    /// </summary>
    /// <summary>The player a "that player" / "that planeswalker's controller"
    /// reference names: the player, or a planeswalker's controller.</summary>
    internal static Majik.Core.Players.Player? ControllerNamedBy(object pick) => pick switch
    {
        Majik.Core.Players.Player p => p,
        Permanent perm => perm.Controller ?? perm.Owner,
        _ => null,
    };

    /// <summary>CR 601.2c, 602.2b — the first target request of an activation
    /// of <paramref name="source"/>'s ability as it would be prompted now, for
    /// a player weighing whether to activate it.</summary>
    internal static TargetRequest PreviewActivation(
        TargetRequest req, GameContext ctx, Player chooser, object source, Func<object, bool>? payable, int x,
        IReadOnlyList<object>? candidates = null)
    {
        ctx = ctx.AsSeenBy(chooser);
        var who = new TargetChooser(chooser, source, X: x) { SourceObject = (source as Card)?.Ref };
        var live = candidates ?? Affordable(Candidates(req.Spec, ctx, who, current: null), payable);
        return Prompted(req, live, OwnPoolEmpty(req), source, who);
    }

    private static bool OwnPoolEmpty(TargetRequest req) =>
        req.Filter is null ? req.LegalCandidates.Count == 0 : req.ReadsItsPhrase;

    /// <summary>CR 601.2f-h — a total that depends on the first target: only the
    /// targets whose total can be paid, while there is one.</summary>
    private static IReadOnlyList<object> Affordable(IReadOnlyList<object> live, Func<object, bool>? payable) =>
        payable is not null && live.Where(payable).ToList() is { Count: > 0 } affordable ? affordable : live;

    private static TargetRequest Prompted(
        TargetRequest req, IReadOnlyList<object> live, bool ownPoolEmpty, object? labelSource, TargetChooser who)
    {
        var prompt = ReferenceEquals(live, req.LegalCandidates)
            ? req
            : req.WithCandidates(live) with { CandidatesSynthesized = ownPoolEmpty && live.Count > 0 };
        prompt = prompt with { SourceIsSpell = who.SourceIsSpell, DamageForecastSource = who.Source as Card };
        if (prompt is CountedDamageTargetRequest damage)
            // The candidate pool has already read the target restriction. The prompt can now show the whole instruction.
            prompt = damage with
            {
                Description = damage.PromptDescription,
                Source = who.Source as Card,
                SourceObject = who.SourceObject,
            };
        if ((prompt.IsEquipTarget || prompt.Effect is Definitions.EffectDef.AttachSource) && who.Source is Permanent attachment
            && (who.SourceObject is null || who.SourceObject == attachment.Ref))
            prompt = new Players.Agents.BotPolicies.AttachmentTargetRequest(prompt, attachment);
        else if (prompt.Effect is Definitions.EffectDef.WhereX
            { Amount: Definitions.QuantityDef.SourcePower or Definitions.QuantityDef.SourceToughness }
            && who.Source is Permanent source && (who.SourceObject is null || who.SourceObject == source.Ref))
            prompt = new Players.Agents.ObjectTurnChangeTargetRequest(prompt, source);
        return labelSource is null ? prompt : prompt.WithSourceLabel(labelSource);
    }

    internal static IReadOnlyList<object> ResolveLivePool(
        TargetRequest req, GameContext ctx, bool synthesizeWhenEmpty = true, object? source = null)
    {
        // #4601 — the request's filter (TargetRequest.Spec). #4131 review — a
        // request with its own filter says what it can target: nothing picked
        // is "nothing", not "anything the description's category names"
        // (Quicksand's "target attacking creature without flying" with no
        // creature attacking).
        if (!synthesizeWhenEmpty && req.ReadsItsPhrase) return req.LegalCandidates;
        return TargetEvaluator.Pool(req.Spec, ctx, new TargetChooser(ctx.Self, source));
    }
}
