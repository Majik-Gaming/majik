using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class StaticWardGrantDefReads : SecondEffectRead<StaticWardGrantDef>
{
    internal override ReadFlow Read(StaticWardGrantDef node, ref ReadContext read)
    {
        read.Add("source/ward grant", "Abilities", ReadTime.Layers);
        read.Role = "operand/static selector";
        read.Time = ReadTime.Layers;
        return ReadFlow.Children;
    }
}
