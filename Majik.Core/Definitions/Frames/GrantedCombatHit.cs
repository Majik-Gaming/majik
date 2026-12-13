using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>Rules 611.3a and 613.1f. Each matching permanent has its own combat-hit trigger.</summary>
internal sealed record GrantedCombatHit(ObjectFilter Recipients, CombatHitConsequence Consequence) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this,
            source => [AbilityEffects.PermanentsHave(source, Recipients, OnPlayerHit(Consequence))],
            requireAbility: true);

    internal static GrantedAbility OnPlayerHit(CombatHitConsequence consequence) =>
        GrantedAbility.Triggered($"Whenever this creature deals combat damage to a player, {consequence.Text}.",
            bearer => new TriggeredAbility(bearer, bearer.Controller ?? bearer.Owner!,
                // Rules 113.7, 510.2 and 603.2c. This occurrence belongs to the bearer that dealt damage.
                new EventTriggerCondition<CombatDamageDealtEvent>((hit, _) =>
                    ReferenceEquals(hit.Source, bearer) && hit.TargetPlayer is not null),
                effects: [consequence.Bind(bearer)]));
}

internal abstract record CombatHitConsequence : IDefinitionData
{
    internal abstract string Text { get; }
    internal abstract IEffect Bind(Permanent bearer);

    internal sealed record Draw(int Count) : CombatHitConsequence
    {
        internal override string Text => Count == 1 ? "draw a card" : $"draw {Count} cards";

        internal override IEffect Bind(Permanent bearer) => Fx.ControllerDraws(bearer, Count, Text);
    }

    internal sealed record PlusOnePlusOneCounter : CombatHitConsequence
    {
        internal override string Text => "put a +1/+1 counter on it";

        internal override IEffect Bind(Permanent bearer) => Effect.WithContext(Text, context =>
        {
            // Rule 400.7. The trigger refers to the object that dealt damage.
            if (context.SourceIsStillThatPermanent(bearer))
                CountersService.Add(bearer, CounterType.PlusOnePlusOne);
        });
    }
}
