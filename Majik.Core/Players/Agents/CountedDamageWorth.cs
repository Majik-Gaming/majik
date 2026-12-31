using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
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
        if (spell.Effect?.CountedDamage() is not { } damage
            || InstructionWorth.DamageAmount(spell.Effect, game.Self, spell: source as Card) is not { } amount) return false;
        if (amount <= 0) return true;
        if (damage.Recipient is not Definitions.Affected.Target)
            return damage.Recipient is Definitions.Affected.Each group && damage.Players == Definitions.DamagedPlayers.None
                && !group.PicksAny(game.Self, amount);
        if (spell.Effect is Definitions.EffectDef.WhereX { Then: Definitions.EffectDef.Instructions }
            && game.Self.PreviewLifeGain(amount) > 0) return false;
        return spell.TargetRequests is [var request]
            && Best(game.Self, source, amount, TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(game.Self, source))) is null;
    }

    internal static object? Best(Player self, object source, int amount, IReadOnlyList<object> candidates,
        int? price = null, DamageSourceInfo? sourceInfo = null, Permanent? excluded = null)
    {
        if (amount <= 0) return null;
        var best = (Target: (object?)null, Rank: Priority.None, Value: 0);
        sourceInfo ??= DamageSourceInfo.Of(source);
        foreach (var target in candidates)
        {
            if (ReferenceEquals(target, excluded)) continue;
            if (DamageFunnel.IntentFor(target, amount, source, combat: false, sourceInfo) is not { } hit) continue;
            var bus = self.Game?.Services.Replacements;
            var result = bus?.Has<DamageIntent>() == true ? bus.PreviewDamageSequence(greatest: false)(hit) : hit;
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
