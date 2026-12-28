using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 608.2d, 903.3. The choice uses the controller's command zone and needs nothing from the trigger event.</summary>
internal sealed class PutOwnedCommanderRow : TriggerInstructionRow
{
    internal override string Id => "put-owned-commander";
    internal override bool Records(EffectDef effect) => effect is EffectDef.PutOwnedCommander { HasteAndReturn: false };
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override bool SaysItsOwnMay => true;
    internal override bool UsesOnlyController => true;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.Contains(PutOwnedCommanderEffectFamily.CommandZone, StringComparison.Ordinal)
        && session.Read<EffectDef.PutOwnedCommander>(NodeKind.Effect, phrase) is { HasteAndReturn: false } move ? move : null;
}
