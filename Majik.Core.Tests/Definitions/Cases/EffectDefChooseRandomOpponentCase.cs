using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefChooseRandomOpponentCase : RecordCase<EffectDef.ChooseRandomOpponent>
{
    private static EffectDef Attack => new EffectDef.AttackChosenPlayerThisCombat(Affected.ThisObject.ThisCreature);

    protected override EffectDef.ChooseRandomOpponent Make() => new(Attack);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.ChooseRandomOpponent(new EffectDef.AttackChosenPlayerThisCombat(new Affected.Target(0))),
        new EffectDef.ChooseRandomOpponent(Attack) { Otherwise = Attack },
    ];

    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new EffectDef.ChooseRandomOpponent(null!))];
}
