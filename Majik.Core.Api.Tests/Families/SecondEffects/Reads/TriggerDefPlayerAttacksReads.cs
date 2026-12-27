using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class TriggerDefPlayerAttacksReads : SecondEffectRead<TriggerDef.PlayerAttacks>
{
    internal override ReadFlow Read(TriggerDef.PlayerAttacks node, ref ReadContext read)
    {
        if (node.AgainstEnchantedPlayer)
            read.Add("subject/declaration", "enchanted player", ReadTime.Event);
        else if (node.ByOpponent)
            read.Add("subject/declaration", "opponent", ReadTime.Event);
        else
            read.Uncovered("subject/" + read.RecordName);
        return ReadFlow.Stop;
    }
}
