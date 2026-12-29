using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class AffectedGraveyardSourceReads : SecondEffectRead<Affected.GraveyardSource>
{
    internal override ReadFlow Read(Affected.GraveyardSource node, ref ReadContext read)
    {
        read.Add("source/graveyard return", "zone identity", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
