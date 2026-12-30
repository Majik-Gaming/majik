using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class ExileTopChoosePlayRow : TriggerInstructionRow
{
    internal override string Id => "exile-top-choose-play";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ExileTopForPlay),
        InstructionHost.Activation, ["exile the top "], RequiredText: ", then choose one of them.");
    internal override bool HasTriggerRoute => false;
    internal override bool Records(EffectDef effect) => effect is EffectDef.ExileTopForPlay { ChooseOne: true };
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.ExileTopForPlay exile && ExileTopForPlayPhrase.PrintChoice(exile) is not null;
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ExileTopForPlayPhrase.ReadChoice(SliceInfo.Lower(phrase.Text));
    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ExileTopForPlay exile ? ExileTopForPlayPhrase.PrintChoice(exile) : null;
}
