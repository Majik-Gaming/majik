using Majik.Core.Definitions;
using Kind = Majik.Core.Definitions.EffectDef.NontokenSacrificeKind;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class OpponentsSacrificeNontokenCase : RecordCase<EffectDef.OpponentsSacrificeNontoken>
{
    protected override EffectDef.OpponentsSacrificeNontoken Make() => new(Kind.Creature);

    internal override IEnumerable<object> Different() => [new EffectDef.OpponentsSacrificeNontoken(Kind.Permanent)];
}
