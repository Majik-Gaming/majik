using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class RevealTopCastReads : SecondEffectRead<EffectDef.RevealTopCast>
{
    internal override ReadFlow Read(EffectDef.RevealTopCast node, ref ReadContext read)
    {
        read.Add("operand/revealed top cast", "other faces", ReadTime.Resolve);
        read.Add("operand/revealed top cast", "additional price", ReadTime.Pay);
        if (node.Fallback == RevealTopCastFallback.DrawIfStillOnTop)
            read.Add("operand/revealed top cast", "same object on top", ReadTime.Resolve);
        if (node.Fallback != RevealTopCastFallback.PutIntoHandIfNotCast)
            read.Add("operand/revealed top cast", "draw replacement", ReadTime.Resolve);
        if (node.MayPutLandTapped)
            read.Add("operand/revealed top cast", "land entry replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
