using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in StaticDamagePreventionDef (#6085, PR B).</summary>
internal static class StaticDamagePreventionDefCases
{
    internal sealed class StaticDamagePreventionDefCase : FrameCase<StaticDamagePreventionDef>
    {
        protected override StaticDamagePreventionDef Make() =>
            new(new(DamageEndpoint.Any, new(DamageEndpointKind.Self), DamageKind.Combat),
                StandingPrevention.AllBut, 1);

        protected override Shown<BuiltAbility> Built(StaticDamagePreventionDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

        protected override Shown<CopySighting> OnACopy(StaticDamagePreventionDef frame) =>
            Shown<CopySighting>.Nothing("the shield is one replacement, counted by Replacements");

        protected override int Replacements(StaticDamagePreventionDef frame) => 1;
    }
}

internal sealed class CounterDamagePreventionDefCase : FrameCase<CounterDamagePreventionDef>
{
    protected override CounterDamagePreventionDef Make() => new(true, true, false, "this creature");
    protected override Shown<BuiltAbility> Built(CounterDamagePreventionDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());
    protected override Shown<CopySighting> OnACopy(CounterDamagePreventionDef frame) =>
        Shown<CopySighting>.Nothing("The copied object's prevention is counted by Replacements.");
    protected override int Replacements(CounterDamagePreventionDef frame) => 1;
}

internal sealed class DamageSuppressionDefCase : FrameCase<DamageSuppressionDef>
{
    protected override DamageSuppressionDef Make() => new(UnpreventableDamage.ControlledCreatureCombat);
    protected override Shown<BuiltAbility> Built(DamageSuppressionDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());
    protected override Shown<CopySighting> OnACopy(DamageSuppressionDef frame) =>
        Shown<CopySighting>.Nothing("The copied marker prohibits prevention while its source remains on the battlefield.");
}
