using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Landfall — Whenever a land you control enters, create [one or two fixed creature tokens]." (CR 603.6a, 603.2c,
/// 111.3): tokens of one or two creature types, with no keyword or flying. Any permanent can be the source.</summary>
internal sealed class LandfallCreatureTokenPartition : TriggeredLinePartition
{
    internal const string Name = "landfall-creature-token";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) => frame is
        { When: TriggerDef.ObjectEnters { IsLandfall: true }, Effect: EffectDef.CreateCreatureTokens };

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            IsLandfall: true, Under: false, SaysWhen: false, NotPutWithThisAbility: false, PrintedReference: null,
        },
        Effect: EffectDef.CreateCreatureTokens
        {
            Count: QuantityDef.Fixed { Value: 1 or 2 }, Keywords: [] or ["Flying"], Abilities.Count: 0,
        } tokens,
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null or "Landfall", Targets.Count: 0,
    } && CreatureTokenEffectFamily.CanWrite(tokens);
}
