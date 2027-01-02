using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class TapOrUntapReads : SecondEffectRead<EffectDef.TapOrUntap>
{
    internal override ReadFlow Read(EffectDef.TapOrUntap node, ref ReadContext read)
    {
        read.Add("operand/tap or untap choice", "tapped status", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
