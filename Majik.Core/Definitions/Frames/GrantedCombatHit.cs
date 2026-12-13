using Majik.Core.Abilities;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>Rules 611.3a and 613.1f. Each matching permanent has its own combat-hit trigger.</summary>
internal sealed record GrantedCombatHit(ObjectFilter Recipients, int DrawCount) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this,
            source => [AbilityEffects.PermanentsHave(source, Recipients, DrawOnPlayerHit(DrawCount))],
            requireAbility: true);

    internal static GrantedAbility DrawOnPlayerHit(int count)
    {
        var draw = count == 1 ? "draw a card" : $"draw {count} cards";
        return GrantedAbility.Triggered($"Whenever this creature deals combat damage to a player, {draw}.",
            bearer => new TriggeredAbility(bearer, bearer.Controller ?? bearer.Owner!,
                // Rules 113.7, 510.2 and 603.2c. This occurrence belongs to the bearer that dealt damage.
                new EventTriggerCondition<CombatDamageDealtEvent>((hit, _) =>
                    ReferenceEquals(hit.Source, bearer) && hit.TargetPlayer is not null),
                effects: [Fx.ControllerDraws(bearer, count, draw)]));
    }
}
