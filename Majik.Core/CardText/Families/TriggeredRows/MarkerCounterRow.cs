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

    internal override bool Reserves(TriggeredAbilityDef frame) =>
        frame.When is not TriggerDef.WatchedDamage && frame.If is not ConditionDef.EntrantComparedWithSource && IsMarkerPlacement(frame);

    private static bool IsMarkerPlacement(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.PutCounters { Who: Affected.ThisObject } put
        && put.Counter != Counters.CounterType.Gold
        && (put.Counter == Counters.CounterType.MinusOneMinusOne
            || CounterWords.Of(put.Counter) is { Kind: CounterWordKind.Marker });

    // Only the events the games of this row make happen.
    internal override bool Accepts(TriggeredAbilityDef frame) => AcceptsBesideItsEvents(frame)
        || IsMarkerPlacement(frame) && frame is
    {
        Optional: false, If: null, Targets.Count: 0,
        Effect: EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: not null } },
    } && frame.When is TriggerDef.EntersSelf or TriggerDef.EntersOrAttacksSelf or TriggerDef.AttacksSelf { While: null }
        or TriggerDef.CombatDamageSelf { To: TriggerPlayer.APlayer } or TriggerDef.YourStep or TriggerDef.EachUpkeep or TriggerDef.Expend
        or TriggerDef.ObjectEnters { OneOrMore: false }
        or TriggerDef.SpellCast
            { Who: TriggerPlayer.You, IsNoncreature: false, IsInstantOrSorcery: false, Nth: null, ManaValue: null };

    /// <summary>The frames whose trigger another partition reads, and which ask this row whether to build them.</summary>
    internal static bool AcceptsBesideItsEvents(TriggeredAbilityDef frame) =>
        AcceptsInstantOrSorcery(frame) || AcceptsTargetedSource(frame);

    // CR 603.2, 122.1a: the source being targeted by any spell or ability puts its counter on it before that resolves.
    private static bool AcceptsTargetedSource(TriggeredAbilityDef frame) => IsMarkerPlacement(frame) && frame is
    {
        Optional: false, If: null, Targets.Count: 0,
        Effect: EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: not null } },
        When: TriggerDef.BecomesTarget
            { PrintedReference: not null, Who: TriggerPlayer.APlayer, SpellOnly: false, FirstEachTurn: false },
    };

    // CR 603.4, 201.5: a named source in the condition supplies "it" for the placement, independently of the cast spell.
    private static bool AcceptsInstantOrSorcery(TriggeredAbilityDef frame) =>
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
