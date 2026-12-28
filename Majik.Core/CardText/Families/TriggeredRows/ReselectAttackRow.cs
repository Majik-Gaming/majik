using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Entry during the declare attackers step, followed by the reselection instruction (CR 603.2, 508.7).
/// It has its own games because the other trigger events' games do not arrange attackers.</summary>
internal sealed class ReselectAttackRow : TriggerOwnEventRow
{
    internal const string Name = "entry-reselect-attack";

    internal override string Id => Name;

    internal override bool Reserves(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.EntersSelfDuringStep || frame.Effect is EffectDef.ReselectAttack;

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelfDuringStep { Step: StepStateType.DeclareAttackers, PrintedReference: not null },
        Effect: EffectDef.ReselectAttack { Who: var who },
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, RequiredAnchor: null,
    } && ReselectAttackEffectFamily.Matches(who, frame.Targets);

    internal override TriggeredAbilityDef? Read(TriggeredWordsAfter words)
    {
        if (words.Trigger is not TriggerDef.EntersSelfDuringStep
            || !ReselectAttackEffectFamily.MayRead(words.Effect)) return null;
        var session = Grammar.Engine.Start(words.Phrase.Card);
        if (session.Read<EffectDef.ReselectAttack>(NodeKind.Effect, new Phrase(words.Effect, words.Phrase.Card))
            is not { } reselect) return null;
        var frame = new TriggeredAbilityDef(words.Trigger, reselect, new Seq<TargetSpec>(session.Targets.ToArray()))
            { Word = words.Word, If = words.Condition };
        return Accepts(frame) ? frame : null;
    }
}
