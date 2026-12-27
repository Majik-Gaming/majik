using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class EffectDefDivideDamageReads : SecondEffectRead<EffectDef.DivideDamage>
{
    internal override ReadFlow Read(EffectDef.DivideDamage node, ref ReadContext read)
    {
        if (read.Reader is InstructionSpellFamily.FamilyName or OrderedStepsSpellFamily.FamilyName
            && node.Amount is QuantityDef.Fixed)
        {
            read.Add("target/divided damage", "damage prevention", ReadTime.Resolve);
            read.Add("target/divided damage", "copy targets", ReadTime.Resolve);
            read.Add("target/divided damage", "zone identity", ReadTime.Resolve);
        }
        return ReadFlow.Children;
    }
}
