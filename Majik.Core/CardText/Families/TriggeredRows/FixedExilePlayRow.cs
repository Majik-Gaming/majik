using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Fixed library exile and time-limited play permission (CR 406, 611.2a).</summary>
internal sealed class FixedExilePlayRow : TriggerInstructionRow
{
    internal override string Id => "fixed-exile-play";
    internal override bool HasTriggerRoute => false;
    internal override bool UsesOnlyController => true;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ExileTopForPlay),
        InstructionHost.TriggerMode, ["exile the top "]);

    internal override bool Records(EffectDef effect) => effect is EffectDef.ExileTopForPlay { ChooseOne: false };
    internal override bool Matches(EffectDef effect) => FixedWords(effect) is not null;
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ExileTopForPlayPhrase.Read(phrase.Text);

    internal override string? Render(EffectDef effect, IRenderer renderer) => FixedWords(effect);

    private static string? FixedWords(EffectDef effect) =>
        effect is EffectDef.ExileTopForPlay { Count: QuantityDef.Fixed } exile ? ExileTopForPlayPhrase.Print(exile) : null;
}
