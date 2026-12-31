using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A mandatory discard with a draw conditional on that discard (CR 608.2c, 701.9a).</summary>
internal sealed class DiscardThenDrawRow : TriggerInstructionRow
{
    internal override string Id => "discard-then-draw";
    internal override bool HasTriggerRoute => false;
    internal override bool UsesOnlyController => true;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.DiscardThenDraw),
        InstructionHost.TriggerMode, ["discard a card. If you do, draw "]);

    internal override bool Records(EffectDef effect) => effect is EffectDef.DiscardThenDraw;
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => phrase.Text switch
    {
        "discard a card. If you do, draw a card" => new EffectDef.DiscardThenDraw(new EffectDef.Draw(QuantityDef.Of(1))),
        "discard a card. If you do, draw two cards" => new EffectDef.DiscardThenDraw(new EffectDef.Draw(QuantityDef.Of(2))),
        _ => null,
    };

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        DiscardThenDrawSpellFamily.PrintInstruction(effect)?.TrimEnd('.');
}
