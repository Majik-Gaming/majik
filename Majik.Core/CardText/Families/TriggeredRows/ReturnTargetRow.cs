using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"return target ... to its owner's hand", "up to one target", several targets (CR 400.3): chosen as the
/// ability is put on the stack (CR 603.3d) and asked again as it resolves (CR 608.2b); several go together.</summary>
internal sealed class ReturnTargetRow : TriggerInstructionRow
{
    internal override string Id => "return-target";

    internal override InstructionHost JoinedHosts => InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["return "];
    internal override bool MatchesJoined(EffectDef effect) => Matches(effect);

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        phrase.Text.StartsWith("return ", StringComparison.Ordinal)
            && (phrase.Text.EndsWith(" owner's hand", StringComparison.Ordinal)
                || phrase.Text.EndsWith(" owners' hands", StringComparison.Ordinal))
            ? grammar.Read<EffectDef.ReturnToOwnersHand>(NodeKind.Effect, phrase) : null;

    internal override bool Records(EffectDef effect) => effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target };

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target { JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => DestroyTargetRow.Several(targets, ZoneType.Battlefield);

    internal override bool Joins(EffectDef effect) => false;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) => true;
}
