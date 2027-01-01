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
            { When: TriggerDef.BecomesTapped { Attached: "enchanted land", Untapped: false } })
        && AuraPolarity(face) == TargetPolarity.Harmful;

    /// <summary>The land with the most mana for one tap, among equals the one of the biggest threat
    /// (<paramref name="weights"/>, <see cref="OpponentThreat.Weights"/>); last one that its next tap destroys anyway.</summary>
    internal static double LandAuraScore(object candidate, Player self, IReadOnlyDictionary<Player, double> weights)
    {
        if (candidate is not Permanent { Controller: { } owner } land) return 0;
        if (!ContextOpponents.AreOpposed(self, owner)) return -100;
        if (Abilities.ManaAbilityCosts.HostTap(land).Destroys) return 1;
        // A repeatable tap for mana gives the host's controller fewer alternatives to the Aura.
        var output = 0;
        foreach (var mana in EffectiveManaAbilities.For(land, owner.Game?.Services.Effects, owner))
            if (mana.TapsAsCost && !ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana))
                output = Math.Max(output, mana.ManaGenerated.CheapestTotal);
        return 100 + 10 * Math.Min(output, 5) + 5 * weights.GetValueOrDefault(owner);
    }

    /// <summary>What tapping <paramref name="source"/> costs its controller through its Auras: a permanent is worth more than the life.</summary>
    internal static int TapHarm(Permanent source) =>
        source.AttachmentSlots == 0 ? 0 : Abilities.ManaAbilityCosts.HostTap(source) is var (life, destroys) && destroys ? 90 + life : life;

    internal static bool TapsCostTheLastLife(Player self, List<ICard> sources)
    {
        var life = 0;
        foreach (var source in sources)
            if (source is Permanent { AttachmentSlots: > 0 } host) life += Abilities.ManaAbilityCosts.HostTap(host).Life;
        return life > 0 && life >= self.LifeTotal;
    }

    internal static TargetPolarity? AuraPolarity(FaceDef face)
    {
        foreach (var ability in face.Abilities)
        {
            if (ability is TriggeredAbilityDef
                { When: TriggerDef.EachUpkeep, Effect: EffectDef.Tap { Who: Affected.AttachedHost } })
                return TargetPolarity.Harmful;
            if (ability is TriggeredAbilityDef
                { When: TriggerDef.YourStep { Step: StateMachine.StepStateType.Upkeep },
                    Effect: EffectDef.PutCounters { Who: Affected.AttachedHost } grow }
                && grow.Counter == Counters.CounterType.PlusOnePlusOne)
                return TargetPolarity.Beneficial;
            if (ability is TriggeredAbilityDef
                {
                    When: TriggerDef.BecomesTapped { Attached: not null and not "equipped creature", Untapped: false },
                    Effect: EffectDef.Destroy { Who: Affected.TriggeringPermanent }
                        or EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController }
                        or EffectDef.LoseLife { Who: LifeLosers.ItsController or LifeLosers.ThatCreaturesController }
                        or EffectDef.Mill { Who: Drawers.ObjectController },
                })
                return TargetPolarity.Harmful;
            if (ability is TriggeredAbilityDef
                {
                    When: TriggerDef.BecomesTapped { Attached: "enchanted creature", Untapped: false },
                    Effect: EffectDef.PutCounters { Who: Affected.TriggeringPermanent } put,
                } && Layers.CounterRules.TryPowerToughness(put.Counter, out var power, out var toughness)
                && (power < 0 || toughness < 0))
                return TargetPolarity.Harmful;
        }
        return null;
    }
}
