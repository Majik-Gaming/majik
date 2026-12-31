using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Follow visible, unconditional damage triggers when evaluating a proposed combat hit.</summary>
internal static class WatchedDamageValue
{
    internal readonly record struct Cost(int Life, bool DestroysDealer);

    internal static Cost For(Player actor, DamageIntent hit)
    {
        if (hit.Target is not { } target || hit.Amount <= 0
            || actor.Game?.Services.Triggers is not { HasWatchedDamage: true } manager) return default;
        var packet = WatchedDamageHit.Of(target, hit.Source, hit.SourceInfo, hit.Amount, hit.IsCombatDamage);
        WatchedSubjectMatches dealers = default;
        WatchedSubjectMatches recipients = default;
        var life = 0;
        var destroys = false;
        foreach (var ability in manager.WatchedDamage)
        {
            if (ability.Definition is not { If: null, Optional: false, Targets.Count: 0, When: TriggerDef.WatchedDamage rule } frame
                || ability.Source is not Permanent { IsPresentOnBattlefield: true } source
                || ability.ControllerNow() is not { HasLost: false } controller
                || !ability.IsActiveFace() || !source.EffectiveAbilities.Contains(ability)
                || hit.Amount < rule.Minimum || !rule.Matches(packet, source, controller, ref dealers, ref recipients)) continue;

            var named = rule.Receiving || rule.Frequency == DamageFrequency.Recipient ? target : hit.Source;
            var namedController = (named as Permanent)?.Controller;
            var affected = frame.Effect switch
            {
                EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController } => namedController,
                EffectDef.DealDamage { Recipient: Affected.TriggeringPlayer } =>
                    rule.NamesPlayer ? target as Player : hit.SourceController,
                EffectDef.LoseLife { Who: LifeLosers.ItsController or LifeLosers.ThatCreaturesController } => namedController,
                EffectDef.GainLife { Who: Drawers.ObjectController } => namedController,
                EffectDef.GainLife => controller,
                _ => null
            };
            life += frame.Effect switch
            {
                EffectDef.GainLife { Amount: QuantityDef.TriggeringEventAmount } when affected == actor => -hit.Amount,
                EffectDef.DealDamage { Amount: QuantityDef.TriggeringEventAmount } when affected == actor => hit.Amount,
                EffectDef.LoseLife { Amount: QuantityDef.TriggeringEventAmount } when affected == actor => hit.Amount,
                _ => 0
            };
            destroys |= named == hit.Source && frame.Effect is EffectDef.Destroy { Who: Affected.TriggeringPermanent };
        }
        return new(life, destroys);
    }
}
