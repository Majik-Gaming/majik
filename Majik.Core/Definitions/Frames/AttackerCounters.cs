using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>The +1/+1 counters a mandatory attack trigger puts on the attacker its event names. They are there before
/// blockers are declared (CR 122.1a, 508.3a, 509.1). Whatever else the ability does is left out.</summary>
internal static class AttackerCounters
{
    /// <summary>How many it puts, or 0 when the ability is not of this kind.</summary>
    internal static int Of(TriggeredAbilityDef frame)
    {
        if (frame is not
            {
                Targets.Count: 0, Optional: false, If: null, FunctionsIn: ZoneType.Battlefield,
                RequiredAnchor: null, EachModeOncePerTurn: false,
            } || !NamesTheAttacker(frame.When)) return 0;
        // Only the plain sequence: another kind can leave a step out (CR 608.2c).
        if (frame.Effect is not EffectDef.Sequence sequence) return CountOf(frame.Effect, frame.When);
        if (sequence.GetType() != typeof(EffectDef.Sequence)) return 0;
        var count = 0;
        foreach (var step in sequence.Steps) count += CountOf(step, frame.When);
        return count;
    }

    /// <summary>Whether <paramref name="attacker"/>, once declared, is the creature that gets them (CR 603.2, 109.5).</summary>
    internal static bool Reaches(TriggerDef when, Permanent attacker, Permanent source, Player controller) => when switch
    {
        TriggerDef.ObjectAttacks any => ReferenceEquals(attacker.Controller, controller) && LiveDefinition.Matches(any.What,
            new LiveScope(source, controller, source.ActiveEffects ?? attacker.ActiveEffects) { AtDeclaration = true }, attacker),
        TriggerDef.WatchedEntersOrAttacks watched => watched.Watches(attacker, source, controller),
        _ => ReferenceEquals(attacker, source),
    };

    private static bool NamesTheAttacker(TriggerDef when) => when
        is TriggerDef.AttacksSelf { While: null } or TriggerDef.EntersOrAttacksSelf or TriggerDef.AttacksOrBlocksSelf
        or TriggerDef.ObjectAttacks { Host: null, Whose: TriggerPlayer.You, Goaded: false }
        or TriggerDef.WatchedEntersOrAttacks { Whose: TriggerPlayer.You };

    // "It" is the attacker of a watched event, and the source where the source itself attacks.
    private static int CountOf(EffectDef effect, TriggerDef when) =>
        effect is EffectDef.PutCounters { Count: > 0 } put && put.Counter == CounterType.PlusOnePlusOne
        && (when is TriggerDef.ObjectAttacks or TriggerDef.WatchedEntersOrAttacks
            ? put.Who is Affected.TriggeringPermanent : put.Who is Affected.ThisObject) ? put.Count : 0;
}
