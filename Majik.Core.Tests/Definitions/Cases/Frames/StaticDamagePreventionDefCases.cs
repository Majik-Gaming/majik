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
