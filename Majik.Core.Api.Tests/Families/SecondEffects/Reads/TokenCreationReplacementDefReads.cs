using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class TokenCreationReplacementDefReads : SecondEffectRead<TokenCreationReplacementDef>
{
    internal override ReadFlow Read(TokenCreationReplacementDef node, ref ReadContext read) => ReadFlow.Stop;
}
