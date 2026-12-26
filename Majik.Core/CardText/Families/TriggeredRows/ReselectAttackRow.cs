using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>The entry in the declare attackers step with "you may reselect which player or permanent target attacking
/// creature is attacking" (CR 508.7). It is no pair of the product: every printed line has both halves, and the
/// instruction has something to do only while a creature attacks, which the games of the other events do not arrange.
/// The "may" is the instruction's own, asked for each creature it moves.</summary>
internal sealed class ReselectAttackRow : TriggerOwnEventRow
{
    internal const string Name = "entry-reselect-attack";

    internal override string Id => Name;

    internal override bool Reserves(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.EntersSelfDuringStep || frame.Effect is EffectDef.ReselectAttack;

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelfDuringStep { PrintedReference: not null },
        Effect: EffectDef.ReselectAttack { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } },
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 1, RequiredAnchor: null,
    };

    internal override TriggeredAbilityDef? Read(TriggeredWordsAfter words)
    {
        if (words.Trigger is not TriggerDef.EntersSelfDuringStep
            || !words.Effect.StartsWith(ReselectAttackEffectFamily.Prefix, StringComparison.Ordinal)) return null;
        var session = Grammar.Engine.Start(words.Phrase.Card);
        if (session.Read<EffectDef.ReselectAttack>(NodeKind.Effect, new Phrase(words.Effect, words.Phrase.Card))
            is not { } reselect) return null;
        var frame = new TriggeredAbilityDef(words.Trigger, reselect, new Seq<TargetSpec>(session.Targets.ToArray()))
            { Word = words.Word, If = words.Condition };
        return Accepts(frame) ? frame : null;
    }
}
