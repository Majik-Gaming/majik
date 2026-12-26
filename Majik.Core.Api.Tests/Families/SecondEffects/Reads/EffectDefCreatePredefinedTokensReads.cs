using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class EffectDefCreatePredefinedTokensReads : SecondEffectRead<EffectDef.CreatePredefinedTokens>
{
    internal override ReadFlow Read(EffectDef.CreatePredefinedTokens node, ref ReadContext read)
    {
        if (read.Reader == "zone-ability")
        {
            read.Add("token recipient", "Controller", ReadTime.Resolve);
            return ReadFlow.Stop;
        }
        if (node.Creator is not null)
        {
            read.Add("operand/token creator", "copy targets", ReadTime.Resolve);
            read.Add("operand/token creator", "player hexproof", ReadTime.Offer);
            read.Add("operand/token creator", "departed player", ReadTime.Resolve);
        }
        return ReadFlow.Children;
    }
}
