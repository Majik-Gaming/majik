using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>The public value of counted damage before targets, with prevention and a shared life gain valued separately.</summary>
internal static class CountedDamageWorth
{
    internal static bool HoldsSpell(GameContext game, ICard source, SpellDefinition spell)
    {
        if (InstructionWorth.DamageAmount(spell.Effect, game.Self, spell: source as Card) is not { } amount) return false;
        if (amount <= 0) return true;
        var damage = CardText.Families.DamageRow.BoundDamage(spell.Effect)!;
        if (damage.Recipient is not Definitions.Affected.Target)
            return damage.Recipient is Definitions.Affected.Each group && damage.Players == Definitions.DamagedPlayers.None
                && !group.PicksAny(game.Self, amount);
        if (spell.Effect is Definitions.EffectDef.WhereX { Then: Definitions.EffectDef.Instructions }
            && game.Self.PreviewLifeGain(amount) > 0) return false;
        return spell.TargetRequests is [var request]
            && Best(game.Self, source, amount, TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(game.Self, source))) is null;
    }

    internal static object? Best(Player self, object source, int amount, IReadOnlyList<object> candidates, int? price = null)
    {
        if (amount <= 0) return null;
        object? best = null;
        var bestValue = 0;
        foreach (var target in candidates)
        {
            if (DamageFunnel.IntentFor(target, amount, source, combat: false) is not { } hit) continue;
            var bus = self.Game?.Services.Replacements;
            var result = bus?.Has<DamageIntent>() == true ? bus.PreviewDamageSequence(greatest: false)(hit) : hit;
            if (result is not { Amount: > 0, Target: { } reached }) continue;
            var value = Value(self, source, reached, result.Amount, price);
            if (value <= 0 || !InstructionWorth.Prefers(target, value, best, bestValue)) continue;
            (best, bestValue) = (target, value);
        }
        return best;
    }

    private static int Value(Player self, object source, object reached, int amount, int? price)
    {
        if (reached is Player player && !player.HasLost && ContextOpponents.AreOpposed(self, player))
        {
            var loss = LifeLossWorth.For(self, player, amount);
            return loss == SacrificeGain.Win ? 1000 : price is null ? Math.Min(40, loss) : 0;
        }
        if (reached is not Permanent { Controller: { } controller } permanent || !ContextOpponents.AreOpposed(self, controller)
            || SacrificeSituation.IsDoomed(permanent)) return 0;
        var deathtouch = source is Permanent dealer && Combat.CombatAbilities.HasDeathtouch(dealer);
        if (!TargetedDamageActivationPolicy.Fells(permanent, amount, deathtouch)
            || price is { } points && SacrificeTradePolicy.Value(permanent) < points) return 0;

        // Preserve damage for the smallest creature that will actually fall. Removing a blocker beats nonlethal face damage.
        return 100 - Math.Clamp(permanent.GetEffectiveToughness() - permanent.MarkedDamage, 0, 50);
    }
}
