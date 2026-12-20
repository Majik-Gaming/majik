using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CreaturesAttackingYouCase : RecordCase<QuantityDef.CreaturesAttackingYou>
{
    protected override QuantityDef.CreaturesAttackingYou Make() => new();
}

internal sealed class PreventCombatDamageThisTurnCase : RecordCase<EffectDef.PreventCombatDamageThisTurn>
{
    protected override EffectDef.PreventCombatDamageThisTurn Make() => new(CardSubtype.Spider);

    internal override IEnumerable<object> Different() => [new EffectDef.PreventCombatDamageThisTurn(CardSubtype.Wolf)];
}
