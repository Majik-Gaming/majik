using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class TakeFromOutsideTheGameReads : SecondEffectRead<EffectDef.TakeFromOutsideTheGame>
{
    private const string Choice = "operand/card outside the game";

    internal override ReadFlow Read(EffectDef.TakeFromOutsideTheGame node, ref ReadContext read)
    {
        read.Add(Choice, "Controller", ReadTime.Resolve);
        if (node.OrFaceUpExile)
        {
            read.Add(Choice, "zone identity", ReadTime.Resolve);
            read.Add(Choice, "zone replacement", ReadTime.Resolve);
        }

        return ReadFlow.Stop;
    }
}
