using Majik.Core.CardText.Families;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class EnchantCreatureFamilyEnchantCreatureDefReads : SecondEffectRead<EnchantCreatureFamily.EnchantCreatureDef>
{
    internal override ReadFlow Read(EnchantCreatureFamily.EnchantCreatureDef node, ref ReadContext read)
    {
        if (node.Allowed is EnchantCreatureFamily.Host.CreatureYouControl
            or EnchantCreatureFamily.Host.CreatureAnOpponentControls
            or EnchantCreatureFamily.Host.CreatureYouDontControl)
        {
            read.Add("target/enchant host", "Controller", ReadTime.Resolve);
            read.Add("operand/attachment", "Controller", ReadTime.PreCheck);
            return ReadFlow.Stop;
        }
        return ReadFlow.Children;
    }
}
