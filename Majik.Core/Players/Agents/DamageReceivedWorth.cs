using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Values a surviving creature's visible damage-received abilities (CR 510.2, 603.2c).</summary>
internal static class DamageReceivedWorth
{
    internal static bool CanMatter(Player seat) => seat.Game?.Services.Triggers.HasDamageReceivedListeners == true;

    internal static double OfSafeBlock(Permanent blocker, Permanent attacker) =>
        OfSurvivedHit(blocker, attacker, attacker.CombatDamagePower(), combat: true);

    internal static double OfSurvivedHit(Permanent recipient, ICard dealer, int hit, bool combat = false)
    {
        if (recipient.Controller is not { } you || !CanMatter(you) || hit <= 0 || !recipient.IsEffectivelyCreature())
            return 0;

        var toughness = combat && dealer is Permanent attacker
            ? BlockKeywordForecast.BlockerToughness(recipient, attacker) : recipient.GetEffectiveToughness();
        if (dealer is Permanent source && CombatAbilities.HasDeathtouch(source)
            || hit + recipient.MarkedDamage >= toughness
            || you.Replacements?.Lessens(new DamageIntent(dealer, hit, TargetCreature: recipient) { IsCombatDamage = combat }) == true)
            return 0;

        var worth = 0.0;
        var abilities = recipient.EffectiveAbilities;
        for (var index = 0; index < abilities.Count; index++)
        {
            if (abilities[index] is not TriggeredAbility
                { Definition: { When: TriggerDef.DamageReceivedSelf, If: null } frame }) continue;

            worth += frame.Effect.SurvivingSourceDamageReward(you);
        }
        return worth;
    }
}
