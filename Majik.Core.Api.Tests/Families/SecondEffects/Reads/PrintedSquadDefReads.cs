using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class PrintedSquadDefReads : SecondEffectRead<PrintedSquadDef>
{
    internal override ReadFlow Read(PrintedSquadDef node, ref ReadContext read) => ReadFlow.Children;
}
