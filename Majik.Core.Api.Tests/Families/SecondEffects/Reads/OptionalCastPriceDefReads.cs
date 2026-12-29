using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class OptionalCastPriceDefReads : SecondEffectRead<OptionalCastPriceDef>
{
    internal override ReadFlow Read(OptionalCastPriceDef node, ref ReadContext read) => ReadFlow.Children;
}
