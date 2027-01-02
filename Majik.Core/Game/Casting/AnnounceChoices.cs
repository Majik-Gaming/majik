using Majik.Core.Decisions;
using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

using Majik.Core.Game.Proposals;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 601.2b — the player announces the modes, the alternative and additional
/// costs they will pay, and X. Nothing is moved or paid.
/// </summary>
internal sealed class AnnounceChoices : ICastStage, IAnnouncesProposal
{
    public string Rule => "601.2b";

    public async Task<CastProposal> RunAsync(CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        var (card, caster, definition, alternative) =
            (proposal.Card, proposal.Caster, proposal.Definition, proposal.Alternative);
        var (agent, ctx) = (context.Agent, context.Game);
        // A player asked to pay chooses again: a choice left on a printed cost
        // by an earlier cast is not this one's.
        var reask = proposal.Payment is { AsksPlayer: true };

        // Every additional cost of the cast that is announced. The one the game
        // itself adds to a cast from the command zone (the commander tax, CR
        // 903.8) is not a choice: CostReduction.TotalCost adds it to each total
        // below and to the one locked in at CR 601.2f.
        if (CastCosts.WhyNot(proposal, ctx, out var announced) is { } notItsCost)
        {
            throw new InvalidOperationException(notItsCost);
        }
        var additional = EveryAdditionalCost(definition, announced);
        if (reask)
            foreach (var choice in additional.OfType<IChooseCostOption>()) choice.ChooseOption(null);
        if (WhyCantPay(additional, caster, card) is { } unpayable) throw new InvalidOperationException(unpayable);
        // CR 601.2b, 702.33g — kicker is announced before modes and targets, so it chooses the spell they are asked of.
        definition = definition.AsAnnounced(additional, alternative);

        if (additional.Exists(c => c is IChooseCostOption))
        {
            var trial = proposal with { Definition = definition, Additional = additional.ToImmutableList(), X = proposal.FixedX };
            var trialContext = new CastDryContext(ctx,
                new ManaAvailability(proposal.Payment?.Context ?? PaymentContext.For(caster)), null);
            await SacrificeCostPrompt.ChooseCostOptionsAsync(
                additional, caster, card, agent, ctx, reask,
                () => ComparisonCastX.Applies(definition)
                    ? !ComparisonCastX.Payable(trial, trialContext, skipMana: proposal.Payment is null).IsEmpty
                    : ActivateManaAbilities.CanPayOption(trial, trialContext, skipMana: proposal.Payment is null),
                ct).ConfigureAwait(false);
        }

        // CR 702.174 — a promised gift can change the targets, so it comes first.
        var giftRecipient = alternative is FaceDownCastCost ? null
            : await PromptForGiftRecipientAsync(card, caster, ctx, agent, ct);

        // CR 700.2 — modes. CR 702.120a — escalate costs for each mode beyond the first.
        var inProgress = context.Stack.FindCast(card);
        if (inProgress is not null)
        {
            inProgress.Definition = definition;
            inProgress.FixedX = proposal.FixedX;
            inProgress.Additional = [.. additional];
        }
        var modes = await PromptForModesAsync(definition, card, caster, ctx, agent, ct);
        if (inProgress is not null) inProgress.Modes = modes;
        if (definition.Escalate is { } escalate && modes.Count > 1)
        {
            var baseMana = proposal.Payment is null
                ? ManaCost.Zero
                : CostReduction.TotalCost(card, caster, ctx.AllPlayers, alternative, additional,
                    xValue: definition.XInManaCost ? proposal.FixedX : null, activePlayer: ctx.ActivePlayer);
            BuildAndPrecheckEscalateCosts(escalate, card, caster, modes.Count - 1, additional, baseMana,
                CastSpend.For(card, caster, alternative));
        }

        // CR 107.3b — a printed alternative cost's objects are chosen before X
        // is read: a Shoal's exiled card defines it.
        await AlternativeCostChoice.ChooseAsync(alternative, caster, card, agent, ctx, reask, ct)
            .ConfigureAwait(false);

        // CR 601.2b, 702.180b — whether a creature is tapped for harmonize, before X.
        if (alternative is HarmonizeAlternativeCost && !additional.Exists(c => c is HarmonizeTapCost)
            && await HarmonizeChoice.ChooseAsync(proposal with { Additional = additional.ToImmutableList() }, context, ct)
                .ConfigureAwait(false) is { } tap)
        {
            additional.Add(tap);
        }

        // What limits X reads the other costs announced (CR 601.2f).
        if (inProgress is not null && inProgress.Additional.Count != additional.Count)
            inProgress.Additional = [.. additional];
        // An ordinary cast already needs a quote to tell whether its price has X. The
        // same quote says whether a colored reduction needs the symbols announced.
        var unannouncedPrice = CostReduction.Quote(card, caster, ctx.AllPlayers, alternative, additional,
            face: null, proposal.FixedX, ctx.ActivePlayer, announced: null, out var needsSymbolChoice);
        var x = proposal.FixedX
            ?? await PromptForXAsync(proposal with
            {
                Definition = definition,
                Additional = additional.ToImmutableList(),
                GiftRecipient = giftRecipient,
                Modes = modes,
            }, ctx, agent, unannouncedPrice, ct);

        if (inProgress is not null)
        {
            inProgress.AnnouncedManaValue = Rules.SpellManaValue.With(card, x ?? 0);
            // CR 202.3e, 903.3e: a live effect may already have read this commander on the stack.
            if (x > 0 && caster.Game is { } game && game.Commanders.IsCommander(card))
                game.Services.Effects.BumpGeneration();
        }

        // CR 119.4 — an additional cost sized by X ("pay X life") learns X now.
        foreach (var variable in additional.OfType<IVariableXAdditionalCost>())
        {
            variable.SetX(x ?? 0);
            if (!variable.CanPay(caster))
            {
                throw new InvalidOperationException(
                    $"Cannot cast {card.Name}: {variable.Description} can't be paid (CR 119.4).");
            }
        }

        var announced601 = proposal with
        {
            Definition = definition,
            Additional = additional.ToImmutableList(),
            GiftRecipient = giftRecipient,
            Modes = modes,
            X = x,
        };
        if (AnnounceMultikicker.AppliesTo(announced601))
        {
            announced601 = await AnnounceMultikicker.ChooseAsync(announced601, context, ct).ConfigureAwait(false);
            if (inProgress is not null) inProgress.Definition = announced601.Definition;
        }
        if (AnnounceSquad.AppliesTo(announced601))
            announced601 = await AnnounceSquad.ChooseAsync(announced601, context, ct).ConfigureAwait(false);
        // An X that crosses a mana-value threshold can turn on a colored discount.
        if (!needsSymbolChoice && proposal.FixedX is null && x > 0 && AnnouncedSymbols.In(unannouncedPrice))
            _ = CostReduction.Quote(card, caster, ctx.AllPlayers, alternative, announced601.Additional,
                face: null, x, ctx.ActivePlayer, announced: null, out needsSymbolChoice);
        var convoke = proposal.Payment is not null && MayAnnounceSymbols(announced601);
        return proposal.Payment is not null && (convoke || needsSymbolChoice)
            ? await AnnounceSymbolsAsync(announced601, context, convoke, ct).ConfigureAwait(false)
            : announced601;
    }

    // A player is paying for a convoke spell with a creature to tap.
    internal static bool MayAnnounceSymbols(CastProposal proposal) =>
        TotalCostPayments.HasConvoke(proposal.Card, proposal.Caster)
        && (proposal.Additional.Exists(c => c is ConvokeAdditionalCost)
            || ConvokeAdditionalCost.AvailableCreatures(proposal.Caster).Count > 0);

    // Both the offer and the live choice price each branch separately.
    // Reducing {2/W} or applying a minimum before choosing life can otherwise
    // give a different answer from the payment.
    internal static IEnumerable<(CastProposal Proposal, TotalCost Total)> PayableAnnouncements(
        CastProposal proposal, CastDryContext trial, ManaCost price, Func<Player, bool>? useHelper = null)
    {
        foreach (var announcement in AnnouncedSymbols.Of(price))
        {
            if (announcement.Life > 0 && !Rules.LifePayment.CanPay(proposal.Caster, announcement.Life)) continue;
            var with = proposal with
            {
                Announced = announcement,
                Additional = announcement.Life == 0
                    ? proposal.Additional
                    : proposal.Additional.Add(new PayLifeAdditionalCost(announcement.Life)),
            };
            var total = DetermineTotalCost.Cheapest(with, trial);
            if (ActivateManaAbilities.CanPay(with, trial, total, useHelper: useHelper)) yield return (with, total);
        }
    }

    /// <summary>
    /// CR 601.2b, after X — where convoke meets a hybrid or Phyrexian cost
    /// (#3923, <see cref="MayAnnounceSymbols"/>), the caster announces the
    /// nonhybrid cost and the life they will pay, among those that can be paid
    /// now; one is taken without asking. The life joins the additional costs,
    /// which pay it once. Cancel throws <see cref="CastCancelledException"/>
    /// with nothing paid (CR 734.1).
    /// </summary>
    private static async Task<CastProposal> AnnounceSymbolsAsync(
        CastProposal proposal, CastStageContext context, bool convoke, CancellationToken ct)
    {
        var (card, caster) = (proposal.Card, proposal.Caster);
        var trial = new CastDryContext(context.Game,
            new ManaAvailability(proposal.Payment!.Context ?? PaymentContext.For(caster)), null);
        var price = DetermineTotalCost.Cheapest(proposal, trial).Mana;
        if (!AnnouncedSymbols.In(price)) return proposal;

        var payable = new List<(CastProposal Proposal, string Label, bool ManaAlonePays)>();
        foreach (var (with, total) in PayableAnnouncements(proposal, trial, price))
        {
            var announcement = with.Announced!;
            var mana = total.Mana;
            var label = announcement.Life == 0 ? $"pay {mana.ToBraceString()}"
                : mana.IsZero ? $"pay {announcement.Life} life"
                : $"pay {mana.ToBraceString()} and {announcement.Life} life";
            payable.Add((with, label, trial.Mana.CanPayWithAnySource(total.Match, total.Spend, card) == ManaAffordability.Payable));
        }
        // None: refused here. Paid unannounced instead, a minimum (Trinisphere)
        // would not apply to the mana left when a Phyrexian pip is paid with life.
        if (payable.Count == 0)
        {
            throw new InvalidOperationException(
                $"Cannot cast {card.Name}: {price.ToBraceString()} cannot be paid (CR 601.2g-h).");
        }
        if (payable.Count == 1) return payable[0].Proposal;

        // What mana alone pays comes first among those that cost the same
        // life: a bot takes the first, and taps no creature it need not.
        payable = payable.OrderBy(p => p.Proposal.Announced!.Life).ThenByDescending(p => p.ManaAlonePays).ToList();
        var options = payable.Select((p, i) => new CostOption(i, p.Label, IsMana: true)).ToList();

        var chosen = await AgentDecisions.Of(context.Agent).Ask(DeclarativeChoice.Of(caster, context.Game, new ChoiceRequest(
            Kind: ChoiceKind.PickN,
            Description: $"{(convoke ? "Convoke: choose" : "Choose")} how to pay {price.ToBraceString()} (CR 601.2b)",
            Min: 1,
            Max: 1,
            Candidates: options.Cast<object>().ToList(),
            Intent: BotIntent.CostOption,
            Optional: false)
        {
            Chooser = caster,
            Cancellable = true,
        }), ct).ConfigureAwait(false);
        return payable[((CostOption)chosen[0]).Index].Proposal;
    }

    /// <summary>
    /// The dry run: every additional cost can be paid, some mode can be
    /// chosen, and X is the least the spell can be announced with (0 unless a
    /// "can't cast" effect rules it out, CR 601.3a).
    /// </summary>
    public DryStep<CastProposal> DryRun(CastProposal proposal, CastDryContext context)
    {
        var (card, caster, definition, alternative) =
            (proposal.Card, proposal.Caster, proposal.Definition, proposal.Alternative);
        if (CastCosts.WhyNot(proposal, context.Game, out var announced) is { } notItsCost) return new(proposal, notItsCost);
        var additional = EveryAdditionalCost(definition, announced);
        if (WhyCantPay(additional, caster, card) is { } unpayable) return new(proposal, unpayable);
        definition = definition.AsAnnounced(additional, alternative);
        if (WhyNoMode(definition, card, context.Game, out _) is { } modeless) return new(proposal, modeless);
        var least = CostReduction.LeastAllowedX(card, caster, alternative) ?? 0;
        var cost = CostReduction.TotalCost(card, caster, context.Game.AllPlayers, alternative, additional,
            activePlayer: context.Game.ActivePlayer);
        return proposal with
        {
            Definition = definition,
            Additional = additional.ToImmutableList(),
            X = proposal.FixedX ?? (alternative as IAlternativeCostWithX)?.X ?? (least > 0 ? least
                : SpellX.IsAnnounced(definition, cost) ? null : SpellX.Unannounced(definition, card, alternative)),
        };
    }

    /// <summary>The costs the spell prints and the ones announced for this cast.</summary>
    private static List<IAdditionalCost> EveryAdditionalCost(
        SpellDefinition definition, IReadOnlyList<IAdditionalCost> offered)
    {
        if (definition.OptionalPrice is null && !offered.Any(cost => cost is KickerPayment))
            return [.. definition.AdditionalCostsOrEmpty, .. offered];
        List<IAdditionalCost> additional = [.. definition.AdditionalCostsOrEmpty];
        foreach (var cost in offered)
        {
            additional.Add(cost);
            if (cost is OptionalCastPayment payment) payment.AddParts(additional);
            if (cost is KickerPayment kicker)
                foreach (var part in kicker.Price.Costs)
                    if (part is not CostDef.Mana) additional.Add(part.AsAdditionalCost());
        }
        return additional;
    }

    /// <summary>CR 601.2b / 601.2h — why one of the additional costs cannot be
    /// paid, or null. Pays nothing: every cost is paid in <see cref="PayCosts"/>.
    /// The spell itself is not part of what pays them.</summary>
    private static string? WhyCantPay(IReadOnlyList<IAdditionalCost> additional, Player caster, ICard card)
    {
        foreach (var part in additional)
            if (!CostWithSource.CanPayForSpell(part, caster, card)) return $"Cannot pay additional cost: {part.Description}";
        return null;
    }

    /// <summary>CR 601.2c / 700.2 — why too few modes can be chosen, or null.</summary>
    private static string? WhyNoMode(
        SpellDefinition definition, ICard card, GameContext ctx, out IReadOnlyList<string?> unavailable)
    {
        unavailable = Array.Empty<string?>();
        if (definition.Modes.Count == 0) return null;
        unavailable = SpellCastFlow.ModeUnavailableReasons(definition, ctx, card);
        return unavailable.Count(r => r == null) >= Math.Max(1, definition.MinModes)
            ? null
            : $"Cannot cast {card.Name}: no mode can be chosen (CR 601.2c / 700.2) — "
                + string.Join(" ", unavailable.Where(r => r != null));
    }

    /// <summary>CR 702.174a. Announce the optional promise before choosing targets.
    /// Legacy spell Gift clauses also use the choice to qualify their casting targets.</summary>
    private static async Task<Player?> PromptForGiftRecipientAsync(
        ICard card, Player caster, GameContext ctx, IPlayerAgent agent, CancellationToken ct)
    {
        if (card is not Card giftCard) return null;
        var legacy = card as IGiftClause;
        if (legacy is null && !PermanentCardGiftDef.IsOfferedOn(giftCard)) return null;
        if (legacy is not null) giftCard.SetHasGiftPromised(false);
        var opponents = ctx.AllPlayers.Where(player => player.IsInGame
            && (legacy is not null || caster.Game is null
                ? !ReferenceEquals(player, caster) : caster.Game.AreOpponents(caster.Id, player.Id))).ToList();
        if (opponents.Count == 0) return null;

        // An empty result declines the additional cost (CR 702.174a).
        var giftRequest = new ChoiceRequest(
            ChoiceKind.PickOne,
            legacy?.Description ?? PermanentCardGiftDef.GiftKeyword,
            Min: 0,
            Max: 1,
            Candidates: opponents.Cast<object>().ToList(),
            Intent: BotIntent.None,
            Optional: true);
        var chosen = await AgentDecisions.Of(agent).Ask(DeclarativeChoice.Of(caster, ctx, giftRequest), ct);
        var giftRecipient = chosen.Count > 0 ? (Player)chosen[0] : null;
        if (legacy is not null && giftRecipient is not null) giftCard.SetHasGiftPromised(true);
        return giftRecipient;
    }

    /// <summary>CR 700.2 / CR 700.2d — modal-spell mode prompt. Returns the
    /// chosen mode index set (one entry for "Choose one", N entries for
    /// "Choose one or more" / "Choose two"). Empty when the spell is not
    /// modal.</summary>
    private static async Task<IReadOnlyList<int>> PromptForModesAsync(
        SpellDefinition definition, ICard card, Player caster, GameContext ctx, IPlayerAgent agent, CancellationToken ct)
    {
        if (definition.Modes.Count == 0) return Array.Empty<int>();

        // CR 601.2c / 700.2 — too few choosable modes makes the cast illegal
        // whatever is picked: the question would have no legal answer, so it
        // is not asked of any seat and the cast is reversed here (the caller
        // rewinds it, CR 734.1; #4610).
        if (WhyNoMode(definition, card, ctx, out var unavailable) is { } modeless)
        {
            throw new InvalidOperationException(modeless);
        }
        // CR 702.42a, 702.120a: a price that buys every mode leaves nothing to choose.
        if (definition.Modes.Count > 1 && definition.MinModes == definition.Modes.Count)
            return [.. Enumerable.Range(0, definition.Modes.Count)];
        var (min, max) = definition.IsMultiMode ? (definition.MinModes, definition.MaxModes) : (1, 1);
        // CR 601.2b — the condition on the extra modes is judged here, as they are announced, and never again.
        if (definition.ModeLimit is { } limit && !limit.Condition.HoldsFor(caster, (Card)card))
            max = limit.Otherwise;
        return await AgentDecisions.Of(agent).Ask(new ChooseOption(
            caster, new DecisionContext(DecisionReason.Modes) { View = ctx }, definition.Modes, min, max)
        {
            Unavailable = unavailable,
            Intents = definition.ModeIntents,
        }, ct);
    }

    /// <summary>CR 702.121 / CR 601.2f / CR 601.2g — build the escalate
    /// additional cost <paramref name="extraModes"/> times (one per mode
    /// chosen beyond the first) and pre-check affordability. Each instance is
    /// a fresh cost from <see cref="EscalateSpec.BuildPerModeCost"/>; the whole
    /// bill is affordability-checked up front so a shortfall can't leave a
    /// half-paid escalate. The built instances are appended to
    /// <paramref name="mergedAdditional"/> so downstream effect / cleanup
    /// machinery can read them AND so the deferred CR 601.2h payment pass
    /// (<see cref="Payment.Execute"/>) pays them alongside the other
    /// additional costs — after target collection, so a targeting failure
    /// aborts before any escalate discard / pay-life is committed. Throws
    /// <see cref="InvalidOperationException"/> when the total escalate cost
    /// can't be paid — making the cast illegal.</summary>
    private static void BuildAndPrecheckEscalateCosts(
        EscalateSpec escalate,
        ICard card,
        Player caster,
        int extraModes,
        List<IAdditionalCost> mergedAdditional,
        ManaCost baseManaCost,
        Mana.ManaSpendContext spend)
    {
        if (extraModes <= 0) return;

        // CR 601.2g — confirm the WHOLE escalate bill is affordable BEFORE the
        // cast proceeds, so a shortfall can't leave a half-paid escalate (one
        // card discarded then the cast aborts). The aggregate probe counts the
        // depletable resource (hand size for discard, life for pay-life); when
        // no probe is supplied this is permissive and the per-cost CanPay guard
        // in the payment still catches a mid-sequence shortfall.
        if (!escalate.CanPayExtraModes(caster, extraModes))
        {
            throw new InvalidOperationException(
                $"Cannot pay Escalate cost ({escalate.Description}) for {card.Name}: " +
                $"insufficient resources for {extraModes} extra-mode payment(s).");
        }

        var escalateMana = ManaCost.Zero;
        var built = new List<IAdditionalCost>(extraModes);
        for (var i = 0; i < extraModes; i++)
        {
            var cost = escalate.BuildPerModeCost(card);
            built.Add(cost);
            if (cost is EscalateManaAdditionalCost manaCost)
            {
                escalateMana = escalateMana.Combine(manaCost.EscalateCost);
                continue;
            }
            if (!cost.CanPay(caster))
            {
                throw new InvalidOperationException(
                    $"Cannot pay Escalate cost ({escalate.Description}) for {card.Name}: " +
                    $"insufficient resources for {extraModes} extra-mode payment(s).");
            }
        }

        // CR 601.2f-g — mana escalate: the base cost plus every extra mode's
        // escalate mana must be affordable, by the cast path's check (floating
        // pool, else untapped sources), not by the floating pool alone.
        if (!escalateMana.IsZero
            && !new ManaAvailability(PaymentContext.For(caster))
                .CanPayOrAnnounceManually(baseManaCost.Combine(escalateMana), spend))
        {
            throw new InvalidOperationException(
                $"Cannot pay Escalate cost ({escalate.Description}) for {card.Name}: " +
                $"insufficient resources for {extraModes} extra-mode payment(s).");
        }
        mergedAdditional.AddRange(built);
    }

    /// <summary>CR 601.2b. Choose X for the proposed spell.</summary>
    private static async Task<int?> PromptForXAsync(
        CastProposal proposal, GameContext ctx, IPlayerAgent agent, ManaCost costBeingPaid, CancellationToken ct)
    {
        var (definition, card, caster, alternativeCost, mergedAdditional, modes) =
            (proposal.Definition, proposal.Card, proposal.Caster, proposal.Alternative, proposal.Additional, proposal.Modes);
        // CR 601.2b / 107.3b — asked when the cost being paid has {X} (or the
        // definition's X sizes a non-mana cost); a spell that reads X but is
        // cast for a cost with no {X} has X = 0.
        if (!SpellX.IsAnnounced(definition, costBeingPaid)) return SpellX.Unannounced(definition, card, alternativeCost);
        var number = new ChooseNumber(caster, new DecisionContext(DecisionReason.X) { View = ctx.Casting(card, definition), Source = card });
        if (ComparisonCastX.Applies(definition))
        {
            var mana = new ManaAvailability(proposal.Payment?.Context ?? PaymentContext.For(caster));
            var dry = new CastDryContext(ctx, mana, null);
            var choices = ComparisonCastX.Payable(proposal, dry, skipMana: proposal.Payment is null);
            return await AgentDecisions.Of(agent).Ask(Targeting.TargetXOptions.Bound(number, choices), ct);
        }
        var largestTargetCount = int.MaxValue;
        if (definition.TargetRequests.Any(static request => request.CountIsX))
        {
            var (requests, _) = ModalTargetLayout.ChosenRequirements(definition.Modes.Count, definition.TargetRequests, modes);
            var chooser = new Targeting.TargetChooser(caster, card, SourceIsSpell: true);
            // CR 115.3, 601.2b–c: each counted slot needs X distinct legal targets.
            foreach (var request in requests)
                if (request is { CountIsX: true })
                {
                    var candidates = Targeting.TargetEvaluator.Candidates(request.Spec, ctx, chooser);
                    largestTargetCount = Math.Min(largestTargetCount, request.SameGraveyard
                        ? Targeting.TargetCandidateService.LargestGraveyard(candidates)
                        : candidates.Distinct(ReferenceEqualityComparer.Instance).Count());
                }
        }
        if (costBeingPaid.HasX && SharedPaymentX.TryLargest(card, caster, ctx, definition, alternativeCost,
            mergedAdditional, out var shared, largestTargetCount, forBot: AssistPolicy.IsBot(agent)))
        {
            number = number with
            {
                Max = shared ?? (largestTargetCount < int.MaxValue ? largestTargetCount : null),
                Suggested = shared,
                UseGivenBounds = true,
            };
        }
        else if (largestTargetCount < int.MaxValue)
        {
            var most = largestTargetCount;
            var mana = new ManaAvailability(PaymentContext.For(caster));
            var spend = CastSpend.For(card, caster, alternativeCost, mergedAdditional);
            var suggested = CostReduction.LargestAffordableX(card, caster, ctx.AllPlayers,
                total => mana.CanPayWithAnySource(total, spend, card), upTo: most,
                alternativeCost, mergedAdditional, ctx.ActivePlayer, out var stopped, maximum: most);
            number = number with
            {
                Max = most,
                CanPayAmount = x => x <= most,
                Suggested = stopped ? null : suggested ?? 0,
            };
        }
        return await AgentDecisions.Of(agent).Ask(number, ct);
    }
}
