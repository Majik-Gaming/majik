using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards.Types;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class MdfcFacePrintedBackSpellCase : RecordCase<MdfcFace.PrintedBackSpell>
{
    protected override MdfcFace.PrintedBackSpell Make() => new("Back", "{2}", [CardType.Artifact], []);

    internal override IEnumerable<object> Different() =>
    [
        new MdfcFace.PrintedBackSpell("Back", "{2}", [CardType.Creature], []),
        new MdfcFace.PrintedBackSpell("Back", "{2}", [CardType.Artifact], [CardSubtype.Equipment]),
    ];
}
