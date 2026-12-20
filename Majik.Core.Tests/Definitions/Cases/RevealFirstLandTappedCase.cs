using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class RevealFirstLandTappedCase : RecordCase<EffectDef.RevealFirstLandTapped>
{
    protected override EffectDef.RevealFirstLandTapped Make() => new();
}
