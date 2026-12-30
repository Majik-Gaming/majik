using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ManaRiderDefHasteForCreatureSubtypeCase : RecordCase<ManaRiderDef.HasteForCreatureSubtype>
{
    protected override ManaRiderDef.HasteForCreatureSubtype Make() => new(CardSubtype.Dragon);

    internal override IEnumerable<object> Different() => [new ManaRiderDef.HasteForCreatureSubtype(CardSubtype.Dinosaur), new ManaRiderDef.HasteForCreatureSubtype()];
}
