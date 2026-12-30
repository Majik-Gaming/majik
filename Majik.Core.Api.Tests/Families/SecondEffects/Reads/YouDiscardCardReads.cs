using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class YouDiscardCardReads : SecondEffectRead<TriggerDef.YouDiscardCard>
{
    internal override ReadFlow Read(TriggerDef.YouDiscardCard node, ref ReadContext read)
    {
        read.Add("subject/discard", "Controller", ReadTime.Event);
        return ReadFlow.Children;
    }
}
