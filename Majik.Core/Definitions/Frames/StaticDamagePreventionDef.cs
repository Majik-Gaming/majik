using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>The older definition form for prevention of noncombat damage to a group.</summary>
public sealed record StaticNoncombatDamagePreventionDef(ObjectFilter Recipients) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        new StaticDamagePreventionDef(new(DamageEndpoint.Any, new(DamageEndpointKind.Filtered, Recipients),
            DamageKind.Noncombat)).Materialize(context);
}

public enum StandingPrevention { All, UpTo, AllBut }

/// <summary>CR 611.3a–b, 615.1, 615.10. A live prevention ability. The amount applies separately
/// to each damage source, and the affected player orders it with other applicable effects (CR 616.1).</summary>
public sealed record StaticDamagePreventionDef(DamageMatch Which, StandingPrevention Prevent = StandingPrevention.All,
    int Amount = 0, ConditionDef? Condition = null, int? MaximumDamage = null) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        var condition = Condition?.AsFilter();
        if (condition is not null && !LiveDefinition.SupportsStatic(condition))
            throw new NotSupportedException("Unsupported live condition for a standing prevention effect.");
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(new StandingDamageShield((Permanent)context.Card, this, condition), standingAbility: ability);
    }

    internal int Prevented(int damage) => MaximumDamage < damage ? 0 : Prevent switch
    {
        StandingPrevention.All => damage,
        StandingPrevention.UpTo => Math.Min(damage, Amount),
        StandingPrevention.AllBut => Math.Max(0, damage - Amount),
        _ => throw new NotSupportedException($"Unknown prevention amount {Prevent}."),
    };

    internal sealed class StandingDamageShield(Permanent source, StaticDamagePreventionDef frame, ObjectFilter? condition)
        : IDamagePrevention
    {
        private readonly bool _shareBoardCondition = condition is not null
            && LiveDefinition.AsksOnlyWhatYouControl(condition, allowOther: false);

        public bool OneShot => false;
        public object? Tag => this;
        internal (StandingPrevention Kind, int Amount, int? Limit) Reduction =>
            (frame.Prevent, frame.Amount, frame.MaximumDamage);

        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
            frame.Prevented(intent.Amount) > 0 && source.IsPresentOnBattlefield
            && source.Controller is { } you
            && frame.Which.Matches(intent, new DamageMatchBindings(you, source.Ref, source))
            && ConditionHolds(you);

        private bool ConditionHolds(Players.Player you)
        {
            if (condition is null) return true;
            var scope = new LiveScope(source, you, source.ActiveEffects);
            return _shareBoardCondition && scope.Effects is { } effects
                ? effects.ReadPlayerGuard(condition, scope, source) : LiveDefinition.Matches(condition, scope, source);
        }

        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) =>
            intent.ReduceByPrevention(frame.Prevented(intent.Amount));
    }
}
