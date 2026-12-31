using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Stack;

namespace Majik.Core.Players.Agents;

internal static class StateChangeTargets
{
    internal static bool IsLandAura(GameContext game, TargetRequest request) => request.SourceIsSpell != false
        && game.Stack.LatestCastBy(game.Self)?.Card is Card { Definition.Faces: [var face, ..] }
        && face.Printed.Subtypes.Contains(CardSubtype.Aura)
        && face.Abilities.Any(static ability => ability is TriggeredAbilityDef
            { When: TriggerDef.BecomesTapped { Attached: "enchanted land" } })
        && AuraPolarity(face) == TargetPolarity.Harmful;

    internal static int LandAuraScore(object candidate, Player self)
    {
        if (candidate is not Permanent { Controller: { } owner } land) return 0;
        if (!ContextOpponents.AreOpposed(self, owner)) return -100;
        // A repeatable tap for mana gives the host's controller fewer alternatives to the Aura.
        var output = 0;
        foreach (var mana in EffectiveManaAbilities.For(land, owner.Game?.Services.Effects, owner))
            if (mana.TapsAsCost && !ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana))
                output = Math.Max(output, mana.ManaGenerated.CheapestTotal);
        return 100 + 10 * Math.Min(output, 5);
    }

    internal static TargetPolarity? AuraPolarity(FaceDef face)
    {
        foreach (var ability in face.Abilities)
        {
            if (ability is TriggeredAbilityDef
                {
                    When: TriggerDef.BecomesTapped { Attached: not null and not "equipped creature" },
                    Effect: EffectDef.Destroy { Who: Affected.TriggeringPermanent }
                        or EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController }
                        or EffectDef.LoseLife { Who: LifeLosers.ItsController or LifeLosers.ThatCreaturesController }
                        or EffectDef.Mill { Who: Drawers.ObjectController },
                })
                return TargetPolarity.Harmful;
            if (ability is TriggeredAbilityDef
                {
                    When: TriggerDef.BecomesTapped { Attached: "enchanted creature" },
                    Effect: EffectDef.PutCounters { Who: Affected.TriggeringPermanent } put,
                } && Layers.CounterRules.TryPowerToughness(put.Counter, out var power, out var toughness)
                && (power < 0 || toughness < 0))
                return TargetPolarity.Harmful;
        }
        return null;
    }
}
