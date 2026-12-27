using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class PrintedSacrificeDefReads : SecondEffectRead<PrintedSacrificeDef>
{
    internal override ReadFlow Read(PrintedSacrificeDef node, ref ReadContext read) => ReadFlow.Children;
}
