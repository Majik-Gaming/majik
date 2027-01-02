using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Game.Proposals;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Core.Game.Casting;

/// <summary>CR 702.132a — one other player may make mana first, then pay any
/// amount of the locked generic cost before the caster pays the rest.
/// <para>The helper pays from their own pool, zero included, once the caster's mana abilities are done. Spending
/// restrictions on that mana still apply to the spell (CR 106.6). The offer counts help from one other seat at most.
/// If the helper gives less than was hoped and the pools can't cover the total, the cast journal takes the whole
/// attempt back, the helper's activations included (CR 734.1).</para></summary>
internal static class Assist
{
    internal const string Keyword = "Assist";

    internal static bool Has(ICard card)
    {
        var abilities = card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is KeywordAbility marker && marker.Keyword.Equals(Keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    // Keep the spell being paid for (CR 106.6), but only the caster owes
    // the spell's object or life costs.
    private static ManaSpendContext Spend(TotalCost total) => ManaSpendContext.ForSpell(total.Spend.Spell!);

    private static TotalCost Share(TotalCost total, int amount) =>
        TotalCost.OfMana(ManaCost.Zero.AddGenericCost(amount), Spend(total), total.Spell,
            $"Assist for {total.What} (CR 702.132a)");

    internal static ManaCost Remaining(ManaCost mana, int covered) =>
        mana.WithGeneric(mana.Generic - Math.Min(covered, mana.PlainGeneric));

    internal static InvalidOperationException Unpaid(ICard card) =>
        new($"Cannot cast {card.Name}: unpaid mana after assist (CR 702.132a, 734.1).");

    internal static int MostAvailable(Player helper, TotalCost total, int generic, bool publicSources = false)
    {
        var spend = Spend(total);
        var pool = Math.Min(generic, helper.SpendablePool(spend).Total);
        if (pool == generic) return pool;
        var mana = new ManaAvailability(PaymentContext.For(helper), publicSources ? BotManaPolicy.MayTapOrSpend : null);
        return GreatestPayable(pool, generic, amount => mana.CanPayWithAnySource(
            ManaCost.Zero.AddGenericCost(amount), spend) == ManaAffordability.Payable);
    }

    // Affordability of generic mana is monotone. The offer needs the best
    // share from one helper, never a sum over other seats.
    private static int GreatestPayable(int low, int high, Func<int, bool> payable)
    {
        while (low < high)
        {
            var middle = low + (high - low - 1) / 2 + 1;
            if (payable(middle)) low = middle;
            else high = middle - 1;
        }
        return low;
    }

    internal sealed record Helper(Player Player, ProducedMana Mana);

    internal static async Task<Helper?> PrepareAsync(CastProposal proposal, CastStageContext stage, CancellationToken ct)
    {
        var total = proposal.Total!;
        var caster = proposal.Caster;
        var others = stage.Game.AllPlayers.Where(p => p != caster && p.IsInGame).ToArray();
        if (others.Length == 0) return null;
        Player? helper = null;
        try
        {
            using var choice = new ProposalPipeline.ChoiceScope(caster);
            var request = new ChoiceRequest(ChoiceKind.PickOne,
                $"Assist: choose another player to help cast {proposal.Card.Name}.", 0, 1, others, Optional: true)
            {
                Chooser = caster,
                Cancellable = true,
                AssistAnswer = AssistPolicy.Pick(others, proposal, AssistPolicy.IsBot(stage.Agent)),
            };
            var selected = await AgentDecisions.Of(stage.Agent).Ask(DeclarativeChoice.Of(caster, stage.Game, request), ct)
                .ConfigureAwait(false);
            helper = selected is [Player volunteer] ? volunteer : null;
            if (helper is null || await RefreshAsync(proposal, ct).ConfigureAwait(false)) return null;

            var produced = new ProducedMana(helper);
            stage.Journal.Record(produced.Reverse);
            var max = MostAvailable(helper, total, total.Mana.PlainGeneric,
                publicSources: AssistPolicy.HasBotPolicy(helper));
            var held = helper.SpendablePool(Spend(total)).Total;
            if (max <= held) return new(helper, produced);

            var view = ForHelper(stage.Game, helper);
            var decisions = PlayerDecisions.Of(helper);
            var amount = await decisions.Ask(Number(helper, view, proposal.Card,
                $"Assist: how much mana do you want available for {proposal.Card.Name}?",
                0, max, AssistPolicy.Suggested(helper, proposal)), ct).ConfigureAwait(false);
            if (await RefreshAsync(proposal, ct).ConfigureAwait(false) || helper.HasLost) return null;
            if (amount <= held) return new(helper, produced);

            var payment = PaymentContext.For(helper) with { Decisions = decisions };
            var cost = Share(total, amount);
            var plan = await Payment.AskAsync(new PaymentRequest(cost, payment, proposal.Card,
                stage.Stack.FindCast(proposal.Card)?.Id), decisions, view, ct).ConfigureAwait(false);
            if (await RefreshAsync(proposal, ct).ConfigureAwait(false) || helper.HasLost) return null;
            if (plan is not null &&
                await Payment.ActivateForAsync(cost, plan, payment, produced, view, ct, proposal: true)
                    .ConfigureAwait(false) is { } refusal)
                throw new InvalidOperationException(refusal.Failure);
            return helper.HasLost ? null : new(helper, produced);
        }
        catch (DecisionInterrupted interruption)
        {
            await RefreshAsync(proposal, ct, interruption.Intake).ConfigureAwait(false);
            return null;
        }
        catch (InvalidOperationException) when (helper is { HasLost: true } && !caster.HasLost)
        {
            return null;
        }
    }

    internal static async Task<TotalCost> PlanCasterManaAsync(CastProposal proposal, CastStageContext stage,
        TotalCost cost, PaymentContext payment, CancellationToken ct)
    {
        if (proposal.Assisting is not { } helper || cost.ManaToPay.PlainGeneric == 0) return cost;
        var canProvide = helper.Player.IsInGame
            ? Math.Min(cost.ManaToPay.PlainGeneric, helper.Player.SpendablePool(Spend(cost)).Total)
            : 0;
        var mana = new ManaAvailability(payment);
        if (!CasterCanCover(0)) throw Unpaid(proposal.Card);
        if (canProvide == 0) return cost;
        var least = canProvide - GreatestPayable(0, canProvide, CasterCanCover);
        var expected = await AgentDecisions.Of(stage.Agent).Ask(Number(proposal.Caster, stage.Game, proposal.Card,
            "Assist: how much generic mana should the caster's mana plan leave for the helper?",
            least, canProvide, least), ct).ConfigureAwait(false);
        return cost.Leaving(Remaining(cost.ManaToPay, expected));

        bool CasterCanCover(int fromCaster)
        {
            var trial = cost.Leaving(Remaining(cost.ManaToPay, canProvide - fromCaster));
            return mana.CanPayOrAnnounceManually(trial.Match, trial.Spend);
        }
    }

    internal static async Task<CastProposal> PayAsync(
        CastProposal proposal, GameContext game, ProposalJournal journal, CancellationToken ct)
    {
        if (proposal.Assisting is not { } helper) return proposal;
        var full = proposal.ToPay!.Leaving(proposal.BeforeAssist!);
        var player = helper.Player;
        var amount = 0;
        if (player.IsInGame)
        {
            var max = Math.Min(full.ManaToPay.PlainGeneric, player.SpendablePool(Spend(full)).Total);
            if (max > 0)
            {
                try
                {
                    using var choice = new ProposalPipeline.ChoiceScope(proposal.Caster);
                    amount = await PlayerDecisions.Of(player).Ask(Number(player, ForHelper(game, player), proposal.Card,
                        $"Assist: how much generic mana will you pay for {proposal.Card.Name}?",
                        0, max, Math.Min(max, AssistPolicy.Suggested(player, proposal))), ct).ConfigureAwait(false);
                    if (await RefreshAsync(proposal, ct).ConfigureAwait(false) || player.HasLost) amount = 0;
                }
                catch (DecisionInterrupted interruption)
                {
                    amount = 0;
                    await RefreshAsync(proposal, ct, interruption.Intake).ConfigureAwait(false);
                }
            }
        }

        var cost = full.Leaving(Remaining(full.ManaToPay, amount));
        var context = proposal.Context!;
        var plan = cost.ManaToPay.ToBraceString() == proposal.ToPay.ManaToPay.ToBraceString()
            ? proposal.Plan with { Activations = [] }
            : Payment.PlanWith(cost, context, [], proposal.Plan.LifePips);
        if (!Payment.Validate(cost, plan, context).IsValid)
            plan = Payment.PlanWith(cost, context, [], proposal.Plan.LifePips);
        // The helper's answer can leave less (or more) than what the caster
        // planned for. Recheck with just the pools; mana activation is over.
        if (!Payment.Validate(cost, plan, context).IsValid)
            throw Unpaid(proposal.Card);

        PaymentReceipt? contribution = null;
        if (amount > 0)
        {
            var share = Share(full, amount);
            var payment = PaymentContext.For(player);
            var allocation = Payment.PlanWith(share, payment, []);
            if (!Payment.Validate(share, allocation, payment).IsValid)
                throw new InvalidOperationException($"Cannot cast {proposal.Card.Name}: assist mana is unavailable (CR 702.132a).");
            contribution = await ProposalPayment.CommitAsync(share, allocation, payment, helper.Mana, ct)
                .ConfigureAwait(false);
            if (!contribution.Paid) throw new InvalidOperationException(contribution.Failure);
            var spent = contribution.Spent;
            journal.Record(() =>
            {
                if (player.IsInGame) player.RefundMana(spent);
            });
        }
        return proposal with { ToPay = cost, Plan = plan, Assistance = contribution };
    }

    private static ChooseNumber Number(Player player, GameContext view, ICard card, string prompt, int min, int max, int suggested) =>
        new(player, new(DecisionReason.X, prompt) { View = view, Source = card }, min, max)
        { IsPaymentAmount = true, UseGivenBounds = true, Suggested = Math.Clamp(suggested, min, max) };

    private static GameContext ForHelper(GameContext game, Player player) =>
        new(player, game.AllPlayers, game.ActivePlayer, game.TurnNumber, game.CurrentPhase, game.Stack,
            landPlayAvailable: false, turnState: game.TurnState);

    private static async ValueTask<bool> RefreshAsync(CastProposal proposal, CancellationToken ct, DeparturePoint? intake = null)
    {
        var changed = await ProposalPipeline.RefreshAsync(proposal.Caster, answered: intake is null, ct, proposal.Targets, intake)
            .ConfigureAwait(false);
        if (changed) ProposalPipeline.RequireLiveProposal(proposal);
        return changed;
    }
}
