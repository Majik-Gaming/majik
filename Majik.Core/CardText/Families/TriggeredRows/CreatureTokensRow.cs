using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Create one to ten fixed creature tokens with no ability in quotes (CR 111.2, 111.3, 111.4, 701.7a). The tokens
/// are the controller's (CR 603.3a), and a replacement applies as they are created (CR 614.16).</summary>
internal sealed class CreatureTokensRow : TriggerInstructionRow
{
    internal override string Id => "creature-tokens";

    internal override bool Records(EffectDef effect) => effect is EffectDef.CreateCreatureTokens;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.CreateCreatureTokens
        { Count: QuantityDef.Fixed { Value: >= 1 and <= 10 }, Abilities.Count: 0 } tokens
        && CreatureTokenEffectFamily.CanWrite(tokens);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.NewToken;

    internal override bool Joins(EffectDef effect) => true;
}
