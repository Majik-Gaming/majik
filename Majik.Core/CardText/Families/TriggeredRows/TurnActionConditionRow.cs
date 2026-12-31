using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.4. A noncreature cast is recorded for the turn.</summary>
internal sealed class TurnActionConditionRow : TriggerConditionRow
{
    internal override string Id => "turn-action-condition";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.CountAtLeast
    {
        Minimum: 1, Negated: false,
        Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.NoncreatureSpellsCast },
    };

    internal override bool AcceptsInstruction(EffectDef effect) => effect is EffectDef.LibraryLook or EffectDef.GainLife
        or EffectDef.CreatePredefinedTokens { Investigate: true };
}
