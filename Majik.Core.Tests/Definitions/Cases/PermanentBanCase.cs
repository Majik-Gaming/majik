using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PermanentBanCase : RecordCase<EffectDef.PermanentBan>
{
    protected override EffectDef.PermanentBan Make() => new(new Affected.Target(0), EffectDef.PermanentBan.Detained, DurationDef.UntilYourNextTurn);
}
