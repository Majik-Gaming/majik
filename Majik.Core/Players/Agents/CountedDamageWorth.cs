using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>The public value of counted damage before targets, with prevention and a shared life gain valued separately.</summary>
internal static class CountedDamageWorth
{
    private enum Priority { None, LifeLoss, Permanent, Win }

    internal static bool HoldsSpell(GameContext game, ICard source, SpellDefinition spell)
    {
        if (ObjectAmountWorth.HoldsDamagePair(game, source, spell)) return true;
        if (FixedTargetDamage(spell.Effect) is > 0 and var fixedAmount && spell.TargetRequests is [var aimed]
            && (StandingDamageForecast.Active(game.Self) || game.Self.Game?.Services.Triggers.HasWatchedSacrifice == true))
        {
            var candidates = TargetEvaluator.Candidates(aimed.Spec, game, new TargetChooser(game.Self, source, SourceIsSpell: true));
            var enemies = candidates.Where(target => IsOpposed(game.Self, target));
            // Other cast policies keep their usual valuations. Hold only if every opposing target takes nothing.
            var hasEnemy = false;
            foreach (var enemy in enemies)
            {
                hasEnemy = true;
                if (StandingDamageForecast.Arriving(game.Self.Replacements, enemy, fixedAmount, source,
                        proposal: new(SpellTarget: enemy)) > 0
                    && !AdverseSacrifice(game.Self, source, enemy, fixedAmount, spell: true)) return false;
            }
            return hasEnemy;
        }
        if (spell.Effect?.CountedDamage() is not { } damage
            || InstructionWorth.DamageAmount(spell.Effect, game.Self, spell: source as Card) is not { } amount) return false;
        if (amount <= 0) return true;
        if (damage.Recipient is not Definitions.Affected.Target)
            return damage.Recipient is Definitions.Affected.Each group && damage.Players == Definitions.DamagedPlayers.None
                && !group.PicksAny(game.Self, amount);
        if (spell.TargetRequests is not [var request]) return false;
        var targets = TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(game.Self, source));
        // The life is worth the card where the damage kills nothing, but not at the cost of the caster's own creature.
        if (spell.Effect is Definitions.EffectDef.WhereX { Then: Definitions.EffectDef.Instructions }
            && game.Self.PreviewLifeGain(amount) > 0)
            return !targets.Any(target => IsOpposed(game.Self, target));
        return Best(game.Self, source, amount, targets, proposedSpell: StandingDamageForecast.Active(game.Self)) is null;
    }

    internal static bool AdverseSacrifice(Player self, object source, object target, int amount, bool spell)
    {
        if (self.Game?.Services.Triggers.HasWatchedSacrifice != true
            || DamageFunnel.IntentFor(target, amount, source, combat: false) is not { } hit
            || WatchedDamageValue.Preview(self, hit, spell ? new DamageProposal(SpellTarget: target) : null) is not
                { Amount: > 0, Target: { } reached } dealt) return false;
        var cost = WatchedDamageValue.For(self, dealt);
        if (cost.Sacrifice <= 0) return false;
        var (rank, gain) = Value(self, reached, dealt.Amount, dealt.SourceInfo?.Deathtouch == true, null, cost.DestroysRecipient);
        return rank != Priority.Win && cost.Sacrifice >= gain;
    }

    private static bool IsOpposed(Player self, object target) => target switch
    {
        Player player => ContextOpponents.AreOpposed(self, player),
        Permanent { Controller: { } controller } => ContextOpponents.AreOpposed(self, controller),
        _ => false,
    };

    internal static int? FixedTargetDamage(EffectDef? effect) =>
        effect is EffectDef.DealDamage
            { Recipient: Affected.Target { Slot: 0 }, Players: DamagedPlayers.None, Dealer: null, Amount: QuantityDef.Fixed amount }
            ? amount.Value : null;

    internal static object? Best(Player self, object source, int amount, IReadOnlyList<object> candidates,
        int? price = null, DamageSourceInfo? sourceInfo = null, Permanent? excluded = null, bool proposedSpell = false)
    {
        if (amount <= 0) return null;
        var best = (Target: (object?)null, Rank: Priority.None, Value: 0);
        sourceInfo ??= DamageSourceInfo.Of(source);
        foreach (var target in candidates)
        {
            if (ReferenceEquals(target, excluded)) continue;
            if (DamageFunnel.IntentFor(target, amount, source, combat: false, sourceInfo) is not { } hit) continue;
            var bus = self.Game?.Services.Replacements;
            var result = bus is null ? hit
                : bus.PreviewSingleDamage(hit, proposedSpell ? new DamageProposal(SpellTarget: target) : null);
            if (result is not { Amount: > 0, Target: { } reached }) continue;
            var watched = WatchedDamageValue.For(self, result);
            var (rank, value) = Value(self, reached, result.Amount, result.SourceInfo?.Deathtouch == true,
                price, watched.DestroysRecipient);
            if (rank is not (Priority.Win or Priority.None))
            {
                if (watched.Life > 0 && LifePayment.IsLethal(self, watched.Life)
                    || watched.Poison > 0 && watched.Poison + self.PoisonCounters >= Player.LethalPoisonCounters) continue;
                var boardCost = watched.Board;
                if (watched.DestroysDealer && source is Permanent permanent && permanent.Controller == self)
                    boardCost += SacrificeTradePolicy.Value(permanent);
                if (boardCost > 0 && boardCost >= value - Math.Max(0, watched.Life)) continue;
                value = int.CreateSaturating(value - (double)Math.Max(0, watched.Life) - boardCost);
            }
            if (rank == Priority.None || rank < best.Rank || rank == best.Rank
                && !InstructionWorth.Prefers(target, value, best.Target, best.Value)) continue;
            best = (target, rank, value);
        }
        return best.Target;
    }

    private static (Priority Rank, int Value) Value(Player self, object reached, int amount, bool deathtouch, int? price,
        bool destroysRecipient)
    {
        if (reached is Player player && !player.HasLost && ContextOpponents.AreOpposed(self, player))
        {
            var loss = LifeLossWorth.For(self, player, amount);
            return loss == SacrificeGain.Win ? (Priority.Win, 0)
                : price is null && loss > 0 ? (Priority.LifeLoss, Math.Min(40, loss)) : default;
        }
        if (reached is not Permanent { Controller: { } controller } permanent || !ContextOpponents.AreOpposed(self, controller)
            || SacrificeSituation.IsDoomed(permanent)
            || !destroysRecipient && !TargetedDamageActivationPolicy.Fells(permanent, amount, deathtouch)) return default;

        // Use the same board value as fixed damage once this permanent is killable.
        var value = SacrificeTradePolicy.Value(permanent);
        return price is { } points && value < points ? default : (Priority.Permanent, value);
    }
}
