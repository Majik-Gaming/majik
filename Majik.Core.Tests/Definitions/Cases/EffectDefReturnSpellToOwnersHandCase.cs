using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReturnSpellToOwnersHandCase : RecordCase<EffectDef.ReturnSpellToOwnersHand>
{
    protected override EffectDef.ReturnSpellToOwnersHand Make() => new(0);

    internal override IEnumerable<object> Different() => [new EffectDef.ReturnSpellToOwnersHand(1)];
}
