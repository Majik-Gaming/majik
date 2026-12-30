using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class GraveyardToLibraryBottomReads : SecondEffectRead<EffectDef.GraveyardToLibraryBottom>
{
    internal override ReadFlow Read(EffectDef.GraveyardToLibraryBottom node, ref ReadContext read)
    {
        read.Add("operand/random library bottom", "zone replacement", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
