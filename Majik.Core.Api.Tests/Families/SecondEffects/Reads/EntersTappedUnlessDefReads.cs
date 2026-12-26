using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class EntersTappedUnlessDefReads : SecondEffectRead<EntersTappedUnlessDef>
{
    internal override ReadFlow Read(EntersTappedUnlessDef node, ref ReadContext read)
    {
        // A copy, a changed subtype or controller, or the loss of the ability can change the entry condition (CR 305.7, 614.12, 707.2).
        if (read.Reader == "enters-tapped-unless-you-control")
        {
            read.Add("source/entry replacement", "Abilities", ReadTime.Event);
            read.Add("operand/entry condition", "Subtypes", ReadTime.Event);
            read.Add("operand/entry condition", "copy", ReadTime.Event);
            read.Add("operand/entry condition", "Controller", ReadTime.Event);
            return ReadFlow.Stop;
        }
        return ReadFlow.Children;
    }
}
