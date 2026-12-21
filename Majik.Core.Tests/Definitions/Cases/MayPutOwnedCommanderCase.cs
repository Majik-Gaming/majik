using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class MayPutOwnedCommanderCase : RecordCase<EffectDef.MayPutOwnedCommander>
{
    protected override EffectDef.MayPutOwnedCommander Make() => new();
}
