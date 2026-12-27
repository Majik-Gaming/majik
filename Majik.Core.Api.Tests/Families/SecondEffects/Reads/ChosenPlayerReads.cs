using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ChosenPlayerReads : SecondEffectRead<Affected.ChosenPlayer>
{
    internal override ReadFlow Read(Affected.ChosenPlayer node, ref ReadContext read)
    {
        read.Add("operand/chosen player", "player hexproof", ReadTime.Resolve);
        read.Add("operand/chosen player", "departed player", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
