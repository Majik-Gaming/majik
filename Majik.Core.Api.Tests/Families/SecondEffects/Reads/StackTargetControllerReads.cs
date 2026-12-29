using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class StackTargetControllerReads : SecondEffectRead<Affected.StackTargetController>
{
    internal override ReadFlow Read(Affected.StackTargetController node, ref ReadContext read)
    {
        read.Add("payment payer", "Controller", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
