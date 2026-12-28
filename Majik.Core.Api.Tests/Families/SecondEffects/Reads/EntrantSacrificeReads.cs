using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class EntrantSacrificeReads : SecondEffectRead<EntrantAtNextEndStep.Sacrifice>
{
    internal override ReadFlow Read(EntrantAtNextEndStep.Sacrifice node, ref ReadContext read)
    {
        read.Add("operand/next end step sacrifice", "zone identity", ReadTime.Resolve);
        read.Add("operand/next end step sacrifice", "Controller", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
