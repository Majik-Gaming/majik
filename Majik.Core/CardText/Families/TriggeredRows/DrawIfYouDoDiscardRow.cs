using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You may draw a card. If you do, discard a card." and "draw two cards. If you do, discard a card" (CR 118.12,
/// 603.5, 608.2c): one instruction, chosen as it resolves. The draw and the discard are the controller's alone.</summary>
internal sealed class DrawIfYouDoDiscardRow : TriggerInstructionRow
{
    private const string Start = "draw ";
    private const string IfYouDo = ". If you do, discard ";

    internal override string Id => "draw-if-you-do-discard";
    internal override bool UsesOnlyController => true;
    internal override bool MayBeOptional(EffectDef effect) => true;
    internal override bool Joins(EffectDef effect) => false;
    internal override bool Records(EffectDef effect) => effect is EffectDef.DrawIfYouDoDiscard;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.DrawIfYouDoDiscard
    {
        Drawing.Count: QuantityDef.Fixed { Value: 1 or 2 }, Discarding: { Count: 1, UpTo: false, UnlessKind: null },
    };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Start, StringComparison.Ordinal)) return null;
        var at = text.IndexOf(IfYouDo, StringComparison.Ordinal);
        if (at < 0) return null;
        if (session.Read<EffectDef.Draw>(NodeKind.Effect, phrase with { Text = text[..at] })
            is not { Count: QuantityDef.Fixed } draw) return null;
        var discard = session.Read<EffectDef.Discard>(NodeKind.Effect,
            phrase with { Text = text[(at + IfYouDo.Length - "discard ".Length)..], AsStep = true });
        return discard is null ? null : new EffectDef.DrawIfYouDoDiscard(draw, discard);
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var loot = (EffectDef.DrawIfYouDoDiscard)effect;
        return renderer.Render(NodeKind.Effect, loot.Drawing) + IfYouDo
            + renderer.Render(NodeKind.Effect, loot.Discarding)["discard ".Length..];
    }
}
