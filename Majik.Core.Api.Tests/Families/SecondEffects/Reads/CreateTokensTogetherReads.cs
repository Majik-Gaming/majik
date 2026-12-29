using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CreateTokensTogetherReads : SecondEffectRead<EffectDef.CreateTokensTogether>
{
    internal override ReadFlow Read(EffectDef.CreateTokensTogether node, ref ReadContext read) => ReadFlow.Children;
}
