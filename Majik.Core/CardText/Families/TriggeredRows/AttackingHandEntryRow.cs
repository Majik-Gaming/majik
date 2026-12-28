using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever this creature attacks, you may put a (creature type) creature card from your hand onto the battlefield
/// tapped and attacking", with pack tactics' "if" or with none (CR 508.3a, 508.4, 603.4). The instruction is read by
/// <see cref="HandEntryEffectFamily"/>.</summary>
internal sealed class AttackingHandEntryRow : TriggerOwnEventRow
{
    internal const string Name = "attacking-hand-entry";
    private const string PackTactics = "Pack tactics";

    internal override string Id => Name;

    internal override bool RequiresCreature => true;

    internal override bool Reserves(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.MayPutFromHand { EntersTappedAndAttacking: true }
        || frame.If is ConditionDef.AttackedWithTotalPower;

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.AttacksSelf { PrintedReference: "this creature", While: null },
        Effect: EffectDef.MayPutFromHand
        {
            What: CostSpellFilter.Both, MaximumManaValue: null, StampsEntry: false, EntersTappedAndAttacking: true,
            AdditionalCounters.Count: 0,
        } put,
        Targets.Count: 0, Optional: false, FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
    } && put.What.CreatureSubtype is { } type && CreatureTypes.IsCreatureType(type)
        && (frame.If is null && frame.Word is null
            || frame.If is ConditionDef.AttackedWithTotalPower && frame.Word == PackTactics);

    internal override TriggeredAbilityDef? Read(TriggeredWordsAfter words)
    {
        if (!words.Effect.EndsWith(" tapped and attacking", StringComparison.Ordinal)
            || HandEntryEffectFamily.Read(words.Effect) is not { } put) return null;
        var frame = new TriggeredAbilityDef(words.Trigger, put) { Word = words.Word, If = words.Condition };
        return Accepts(frame) ? frame : null;
    }

    internal override string? Render(TriggeredAbilityDef frame) =>
        Accepts(frame) ? HandEntryEffectFamily.Words((EffectDef.MayPutFromHand)frame.Effect) : null;
}
