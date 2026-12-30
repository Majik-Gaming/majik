using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GainTypeUntilEndOfTurnCase : RecordCase<EffectDef.GainTypeUntilEndOfTurn>
{
    protected override EffectDef.GainTypeUntilEndOfTurn Make() => new(new Affected.Target(0), CardType.Artifact);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.GainTypeUntilEndOfTurn(new Affected.Target(1), CardType.Artifact),
        new EffectDef.GainTypeUntilEndOfTurn(new Affected.Target(0), CardType.Enchantment),
    ];
}
