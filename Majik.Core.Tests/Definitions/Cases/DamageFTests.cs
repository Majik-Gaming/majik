using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticDamageRedirectionCase : FrameCase<StaticDamageRedirectionDef>
{
    protected override StaticDamageRedirectionDef Make() =>
        new(new(DamageEndpoint.Any, new(DamageEndpointKind.You)), new(DamageDestinationKind.Self), OnlyUntapped: true);

    protected override Shown<BuiltAbility> Built(StaticDamageRedirectionDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(StaticDamageRedirectionDef frame) =>
        Shown<CopySighting>.Nothing("the redirection is counted by Replacements");

    protected override int Replacements(StaticDamageRedirectionDef frame) => 1;
}

internal sealed class RedirectDamageCase : RecordCase<EffectDef.RedirectDamage>
{
    protected override EffectDef.RedirectDamage Make() =>
        new(new(new(DamageEndpointKind.ChosenSource), DamageEndpoint.Any), new(DamageDestinationKind.SourceController),
            true, "the next time a source of your choice would deal damage this turn, that damage is dealt to that source's controller instead");
}
