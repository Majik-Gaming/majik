using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You may discard a card. If you do, draw a card" or "draw two cards" (CR 118.12, 603.5, 608.2c): the card is
/// discarded as the ability resolves, and only a discard draws. The offer is part of the instruction, so the frame asks no
/// second "may". It needs only the controller. The two events whose pairs
/// <see cref="OptionalDiscardDrawPartition"/> proves stay there.</summary>
internal sealed class OptionalDiscardDrawRow : TriggerInstructionRow
{
    private const string Start = "you may discard a card. If you do, draw ";
    private const string OneCard = Start + "a card";
    private const string TwoCards = Start + "two cards";

    internal override string Id => "may-discard-to-draw";
    internal override bool SaysItsOwnMay => true;
    internal override bool UsesOnlyController => true;
    internal override bool Joins(EffectDef effect) => false;
    internal override bool Records(EffectDef effect) => effect is EffectDef.OptionalDiscardDraw;
    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => phrase.Text switch
    {
        OneCard => new EffectDef.OptionalDiscardDraw(new EffectDef.Draw(QuantityDef.Of(1))),
        TwoCards => new EffectDef.OptionalDiscardDraw(new EffectDef.Draw(QuantityDef.Of(2))),
        _ => null,
    };

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is not EffectDef.OptionalDiscardDraw { Then.Count: var count } ? null
        : count == QuantityDef.Of(1) ? OneCard : count == QuantityDef.Of(2) ? TwoCards : null;
}
