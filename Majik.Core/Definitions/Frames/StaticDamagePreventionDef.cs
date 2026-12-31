using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>"Prevent all noncombat damage that would be dealt to [permanents]" (CR 615.1, 611.3a): a
/// static ability's prevention, in force while its source is on the battlefield and has it.</summary>
public sealed record StaticNoncombatDamagePreventionDef(ObjectFilter Recipients) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(new NoncombatDamagePreventionShield((Permanent)context.Card, ability,
            new DamageMatch(DamageEndpoint.Any, new(DamageEndpointKind.Filtered, Recipients), DamageKind.Noncombat)));
    }

    private sealed class NoncombatDamagePreventionShield(Permanent source, IAbility ability, DamageMatch match)
        : IDamagePrevention
    {
        public bool OneShot => false;
        public object? Tag => this;

        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
            intent.Amount > 0 && source.IsPresentOnBattlefield && source.HasAttachedAbility(ability) && source.Controller is { } you
            && match.Matches(intent, new DamageMatchBindings(you, source.Ref, source));

        // CR 615.1 — the damage is prevented entirely.
        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) => null;
    }
}
