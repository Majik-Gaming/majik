using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>
/// CR 702.121a — melee: "Whenever this creature attacks, it gets +1/+1 until end
/// of turn for each opponent you attacked with a creature this combat." Each
/// instance triggers separately (CR 702.121b). The opponents are read from the
/// combat's declaration history as the trigger resolves (CR 508.6,
/// <see cref="Majik.Core.Combat.CombatState.OpponentsAttackedBy"/>). Built only
/// through <see cref="KeywordTriggers"/>.
/// </summary>
public static class Melee
{
    /// <summary>The melee trigger of <paramref name="source"/>.</summary>
    public static TriggeredAbility Build(Permanent source, Player controller) => Build(source, controller, restored: null);

    /// <summary>As <see cref="Build(Permanent, Player)"/>; <paramref name="restored"/> is the identity of a
    /// firing a copy of the game carries (#6048).</summary>
    internal static TriggeredAbility Build(Permanent source, Player controller, TriggerIdentity? restored)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(controller);
        return new TriggeredAbility(
            source: source,
            controller: controller,
            condition: Triggers.OnAttackSelf(source),
            effects: new IEffect[]
            {
                new Effect($"{source.Name}: Melee — +1/+1 EOT for each opponent you attacked this combat", rc =>
                {
                    var you = rc.You(source);
                    var attacked = Majik.Core.Combat.CombatStatus.Of(you)?.OpponentsAttackedBy(you).Count ?? 0;
                    if (attacked == 0) return ValueTask.CompletedTask;
                    // The one power and toughness node: a source that has left is a new object and
                    // gets nothing (CR 400.7), and the bonus ends in cleanup (CR 514.2, 613.4c).
                    var bonus = new QuantityDef.Fixed(attacked);
                    return new EffectDef.ModifyPt(new Affected.ThisObject(), bonus, bonus, DurationDef.UntilEndOfTurn)
                        .Resolve(new EffectContext(rc, source));
                }),
            },
            activeZones: new[] { ZoneType.Battlefield },
            targets: null, interveningIf: null, targetRequests: null, activeWhen: null, modeRequest: null,
            damageDivision: null, optionalPrompt: null, interveningIfFor: null, targetRequestsFor: null, restored: restored)
        {
            KeywordName = "Melee",
            // A copy of the game builds this again for its own bearer (#6048, CR 113.7a, 603.3a).
            Program = TriggerProgram.OfKeyword("Melee"),
        };
    }
}
