using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class RepeatThisTurnReads : SecondEffectRead<EffectDef.RepeatThisTurn>
{
    internal override ReadFlow Read(EffectDef.RepeatThisTurn node, ref ReadContext read) => ReadFlow.Children;
}
