using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"return target ... to its owner's hand", "up to one target", several targets (CR 400.3): chosen as the
/// ability is put on the stack (CR 603.3d) and asked again as it resolves (CR 608.2b); several go together.</summary>
internal sealed class ReturnTargetRow : TriggerInstructionRow
{
    private const string Return = "return ";
    private const string Hand = " to its owner's hand";
    private const string It = "it";

    internal override string Id => "return-target";

    internal override InstructionHost JoinedHosts => InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["return "];
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target { JoinedSource: null } };

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        phrase.Text.StartsWith("return ", StringComparison.Ordinal)
            && (phrase.Text.EndsWith(" owner's hand", StringComparison.Ordinal)
                || phrase.Text.EndsWith(" owners' hands", StringComparison.Ordinal))
            ? grammar.Read<EffectDef.ReturnToOwnersHand>(NodeKind.Effect, phrase) : null;

    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target or Affected.TriggeringPermanent };

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is not EffectDef.ReturnToOwnersHand { Who: Affected.TriggeringPermanent { PrintedReference: var noun } }
            ? TriggerOffer.None : noun == It ? TriggerOffer.WatchedSubject : TriggerOffer.Object;

    // "It" after damage, "that creature" or "that permanent" after it became a target: the events whose games return it.
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.ReturnToOwnersHand { Who: Affected.TriggeringPermanent { PrintedReference: var noun } }
        || (noun == It ? trigger is TriggerDef.WatchedDamage : trigger is TriggerDef.BecomesTarget);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Return, StringComparison.Ordinal)
            || !phrase.Text.EndsWith(Hand, StringComparison.Ordinal)) return null;
        var noun = phrase.Text[Return.Length..^Hand.Length];
        if (noun == TargetSpec.CreatureThatPlayerControls.Description)
            return new EffectDef.ReturnToOwnersHand(new Affected.Target(session.DeclareTarget(TargetSpec.CreatureThatPlayerControls)));
        return phrase.Referent == Referent.TriggeringPermanent && noun is It or "that creature" or "that permanent"
            ? new EffectDef.ReturnToOwnersHand(new Affected.TriggeringPermanent(noun)) : null;
    }

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target { JoinedSource: null } or Affected.TriggeringPermanent };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => effect is EffectDef.ReturnToOwnersHand { Who: Affected.TriggeringPermanent }
        ? targets.Count == 0
        : targets is [var target] && target == TargetSpec.CreatureThatPlayerControls
            || DestroyTargetRow.Several(targets, ZoneType.Battlefield);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ReturnToOwnersHand { Who: Affected.TriggeringPermanent { PrintedReference: { } noun } }
            ? Return + noun + Hand
        : effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target target }
            && renderer.Target(target.Slot) == TargetSpec.CreatureThatPlayerControls
            ? Return + TargetSpec.CreatureThatPlayerControls.Description + Hand : null;

    internal override bool Joins(EffectDef effect) => false;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) => true;
}
