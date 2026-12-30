using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 202.3, 400.3, 603.3d, 608.2b. A controller's unfiltered cast trigger returning up to one opposing nonland
/// permanent no more expensive than that spell.</summary>
internal sealed class CastManaValueBouncePartition : TriggeredLinePartition
{
    internal const string Name = "cast-mana-value-bounce";

    internal const string Instruction = "return up to one target nonland permanent an opponent controls with mana value "
        + "less than or equal to that spell's mana value to its owner's hand";

    internal override string Id => Name;

    // Its own target only: a return of any other target is the trigger product's.
    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target }
        && frame.Targets is [var target] && target == TargetSpec.OpposingNonlandPermanentWithinCastManaValue;

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.SpellCast { Who: TriggerPlayer.You, Spell: null, Nth: null, ManaValue: null },
        Effect: EffectDef.ReturnToOwnersHand { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } },
        Targets: [var target],
        Optional: false, If: null, Word: null, RequiredAnchor: null, FunctionsIn: ZoneType.Battlefield,
    } && target == TargetSpec.OpposingNonlandPermanentWithinCastManaValue;

    internal static (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? Read(
        TriggerDef trigger, string effect, string? word, ConditionDef? condition)
    {
        if (effect != Instruction) return null;
        var target = TargetSpec.OpposingNonlandPermanentWithinCastManaValue;
        var node = new TriggeredAbilityDef(trigger, new EffectDef.ReturnToOwnersHand(new Affected.Target(0)), Seq.Of(target))
        {
            Word = word,
            If = condition,
        };
        return Matches(node) ? (node, [target]) : null;
    }
}
