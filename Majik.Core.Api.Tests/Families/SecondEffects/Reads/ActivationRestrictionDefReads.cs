using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ActivationRestrictionDefReads : SecondEffectRead<ActivationRestrictionDef>
{
    internal override ReadFlow Read(ActivationRestrictionDef node, ref ReadContext read)
    {
        read.Add("source/activation restriction", "Abilities", ReadTime.Offer);
        if (node.ChosenName) read.Add("operand/activation source", "Name", ReadTime.Offer);
        else if (node.Permanents is null) read.Add("operand/activation source", "attachment", ReadTime.Offer);
        read.Role = "operand/activation source";
        read.Time = ReadTime.Offer;
        return ReadFlow.Children;
    }
}
