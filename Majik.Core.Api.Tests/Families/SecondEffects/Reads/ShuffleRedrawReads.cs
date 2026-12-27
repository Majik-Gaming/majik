using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ShuffleRedrawReads : SecondEffectRead<EffectDef.ShuffleRedraw>
{
    internal override ReadFlow Read(EffectDef.ShuffleRedraw node, ref ReadContext read)
    {
        if (read.Reader == InstructionSpellFamily.FamilyName)
        {
            read.Add("shuffle batch", "zone replacement", ReadTime.Resolve);
            if (node.Count != 0) read.Add("redraw", "draw replacement", ReadTime.Resolve);
        }
        return ReadFlow.Stop;
    }
}
