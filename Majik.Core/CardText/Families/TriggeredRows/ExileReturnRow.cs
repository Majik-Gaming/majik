using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "exile [target], then return it to the battlefield under its owner's control", at once or at the next end step
/// (CR 400.7, 603.7a), one target or "up to one": the phrase is <see cref="ExileReturnPhrase"/>'s, as a spell's is. Words
/// that name a second target, or act on the returned card in a following sentence, are not read.
/// </summary>
internal sealed class ExileReturnRow : TriggerInstructionRow
{
    internal override string Id => "exile-return";

    internal override bool Records(EffectDef effect) => effect is EffectDef.ExileThenReturn;

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.ExileThenReturn { Who: Affected.Target { JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        One(targets, ZoneType.Battlefield);

    // It reads nothing an earlier step did, but no game joins it.
    internal override bool Joins(EffectDef effect) => false;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) => true;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ExileReturnPhrase.Read(phrase, session);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ExileThenReturn made ? ExileReturnPhrase.Write(made, renderer) : null;
}
