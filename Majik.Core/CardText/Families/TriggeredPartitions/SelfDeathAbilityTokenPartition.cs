using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"When this creature dies, create a [token] with [an ability in quotes]." (CR 603.6c, 700.4, 111.3): one token
/// that has the ability its own games play.</summary>
internal sealed class SelfDeathAbilityTokenPartition : TriggeredLinePartition
{
    internal const string Name = "self-death-ability-token";
    internal override string Id => Name;
    internal override bool RequiresCreature => true;

    internal override bool Owns(TriggeredAbilityDef frame) => frame is
        { When: TriggerDef.DiesSelf, Effect: EffectDef.CreateCreatureTokens { Abilities: [ActivatedAbilityDef] } };

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.DiesSelf { PrintedReference: { } self },
        Effect: EffectDef.CreateCreatureTokens
        {
            Count: QuantityDef.Fixed { Value: 1 }, Keywords: [] or ["Flying"], Abilities: [var ability],
        } tokens,
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0,
    } && (self == "this creature" || !self.StartsWith("this ", StringComparison.OrdinalIgnoreCase))
        && CreatureTokenEffectFamily.IsTokenActivation(ability) && CreatureTokenEffectFamily.IsOneColorToken(tokens);
}
