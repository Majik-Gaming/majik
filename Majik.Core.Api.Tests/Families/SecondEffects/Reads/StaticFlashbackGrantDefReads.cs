using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class StaticFlashbackGrantDefReads : SecondEffectRead<StaticFlashbackGrantDef>
{
    internal override ReadFlow Read(StaticFlashbackGrantDef node, ref ReadContext read)
    {
        var grantRole = node.DuringYourTurn ? "source/own-turn graveyard grant" : "source/graveyard grant";
        read.Add(grantRole, "Controller", ReadTime.Offer);
        read.Add(grantRole, "cost increase", ReadTime.Offer);
        return ReadFlow.Stop;
    }
}
