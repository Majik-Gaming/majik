using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CastWayDefReads : SecondEffectRead<CastWayDef>
{
    internal override ReadFlow Read(CastWayDef node, ref ReadContext read) => ReadFlow.Children;
}
