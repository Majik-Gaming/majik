using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class DrawThenReads : SecondEffectRead<EffectDef.DrawThen>
{
    internal const string Role = "operand/draw result";
    internal const string Replacement = "additional draws";
    internal const string Redirect = "another player draws";

    internal override ReadFlow Read(EffectDef.DrawThen node, ref ReadContext read)
    {
        read.Add(Role, Replacement, ReadTime.Resolve);
        read.Add(Role, Redirect, ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
