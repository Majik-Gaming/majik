using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Draw, gain or lose an amount counted as the ability resolves (CR 608.2h): "draw a card for each ...", "you gain
/// life equal to ...". The controller draws and gains; "you" or each opponent loses (CR 109.5, 119.3, 121.1).</summary>
internal sealed class CountedAmountRow : TriggerInstructionRow
{
    internal override string Id => "counted";

    internal override bool Records(EffectDef effect) => false;

    internal override bool Matches(EffectDef effect) => effect.PlayerAmount is { } amount && CountQuantityFamily.IsCounted(amount);

    // "another creature" and "other creature" are measured from the source (CR 113.7a).
    internal override TriggerOffer Needs(EffectDef effect) =>
        effect.PlayerAmount is { } amount && ReadsTheSource(amount) ? TriggerOffer.Source : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith("you lose ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("each opponent loses ", StringComparison.Ordinal)
            ? session.Read<EffectDef.LoseLife>(NodeKind.Effect, phrase with { AsStep = true })
            : null;

    internal static bool ReadsTheSource(QuantityDef amount) =>
        amount.AsCounted?.Expression is Layers.Quantity.CountOf { Selector: Targeting.ZoneSelector { Filter: var filter } }
        && !LiveDefinition.NeedsNoSource(filter);
}
