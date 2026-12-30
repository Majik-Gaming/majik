using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class YourSecondMainPhaseReads : SecondEffectRead<TriggerDef.YourSecondMainPhase>
{
    internal override ReadFlow Read(TriggerDef.YourSecondMainPhase node, ref ReadContext read)
    {
        read.Add("subject/second main phase", "Controller", ReadTime.Event);
        return ReadFlow.Children;
    }
}
