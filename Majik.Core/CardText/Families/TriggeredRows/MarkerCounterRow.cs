using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// CR 122.1, 122.1a, 603.1, 201.5, 400.7: a mandatory trigger that puts marker or -1/-1 counters on its own source. A gold
/// counter keeps its older proof; a keyword or stun counter on the source has none here.
/// </summary>
internal sealed class MarkerCounterRow : TriggerOwnEventRow
{
    internal const string Name = "marker-counter";

    internal override string Id => Name;

    // The shared event and source-counter rows prove the attack-or-block pair (CR 508.3a, 509.3a, 122.1a).
    internal override bool Reserves(TriggeredAbilityDef frame) =>
        frame.If is not ConditionDef.EntrantComparedWithSource && IsMarkerPlacement(frame)
        && frame is not
        {
            When: TriggerDef.AttacksOrBlocksSelf,
            Effect: EffectDef.PutCounters { Counter: Counters.CounterType.MinusOneMinusOne },
        };

    private static bool IsMarkerPlacement(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.PutCounters { Who: Affected.ThisObject } put
        && put.Counter != Counters.CounterType.Gold
        && (put.Counter == Counters.CounterType.MinusOneMinusOne
            || CounterWords.Of(put.Counter) is { Kind: CounterWordKind.Marker });

    // Only the events the games of this row make happen.
    internal override bool Accepts(TriggeredAbilityDef frame) => AcceptsInstantOrSorcery(frame)
        || IsMarkerPlacement(frame) && frame is
    {
        Optional: false, If: null, Targets.Count: 0,
        Effect: EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: not null } },
    } && frame.When is TriggerDef.EntersSelf or TriggerDef.EntersOrAttacksSelf or TriggerDef.AttacksSelf { While: null }
        or TriggerDef.CombatDamageSelf { To: TriggerPlayer.APlayer } or TriggerDef.YourStep or TriggerDef.Expend
        or TriggerDef.ObjectEnters { OneOrMore: false }
        or TriggerDef.SpellCast
            { Who: TriggerPlayer.You, IsNoncreature: false, IsInstantOrSorcery: false, Nth: null, ManaValue: null };

    // CR 603.4, 201.5: a named source in the condition supplies "it" for the placement, independently of the cast spell.
    internal static bool AcceptsInstantOrSorcery(TriggeredAbilityDef frame) =>
        IsMarkerPlacement(frame) && frame is
        {
            When: TriggerDef.SpellCast { Who: TriggerPlayer.You, IsInstantOrSorcery: true, Nth: null, ManaValue: null },
            Optional: false, Targets.Count: 0,
            Effect: EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: not null } } put,
        } && CounterWords.Of(put.Counter) is { Kind: CounterWordKind.Marker }
        && (frame.If is null
            || frame.If is ConditionDef.SelfHasFewerCounters { PrintedReference: not "it" } threshold
            && threshold.Kind == put.Counter);
}
