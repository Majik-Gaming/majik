using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.10a, 613.4c: the source's effective power as this resolves supplies the adjustment.</summary>
internal sealed class DoubleSourcePowerRow : TriggerInstructionRow
{
    private const string Double = "double ";
    private const string Power = "'s power until end of turn";
    internal override string Id => "double-source-power";
    internal override bool Records(EffectDef effect) => effect is EffectDef.DoubleSourcePower;
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.SourcePermanent;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.Length > Double.Length + Power.Length && phrase.Text.StartsWith(Double, StringComparison.Ordinal)
        && phrase.Text.EndsWith(Power, StringComparison.Ordinal)
        && EffectPhrases.Subject(session, phrase, phrase.Text[Double.Length..^Power.Length]) is Affected.ThisObject self
            ? new EffectDef.DoubleSourcePower(self) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.DoubleSourcePower power ? Double + renderer.Render(NodeKind.Filter, power.Who) + Power : null;
}
