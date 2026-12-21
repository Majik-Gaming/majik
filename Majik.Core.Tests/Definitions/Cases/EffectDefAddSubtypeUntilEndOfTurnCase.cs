using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefAddSubtypeUntilEndOfTurnCase : RecordCase<EffectDef.AddSubtypeUntilEndOfTurn>
{
    protected override EffectDef.AddSubtypeUntilEndOfTurn Make() =>
        new(new Affected.ThisObject(), CardSubtype.Dragon);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Who = new Affected.Target(0) },
        Make() with { Subtype = CardSubtype.Human },
    ];
}
