using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ReplaceYourColoredManaReads : SecondEffectRead<EffectDef.ReplaceYourColoredMana>
{
    internal override ReadFlow Read(EffectDef.ReplaceYourColoredMana node, ref ReadContext read)
    {
        read.Add("mana output", "spending restriction", ReadTime.Pay);
        return ReadFlow.Stop;
    }
}
