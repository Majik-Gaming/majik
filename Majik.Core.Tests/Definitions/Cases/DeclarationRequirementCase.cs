using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DeclarationRequirementCase : RecordCase<DeclarationRequirement>
{
    protected override DeclarationRequirement Make() => new(DeclarationAction.Attack, DurationDef.UntilEndOfTurn);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Lasts = DurationDef.UntilEndOfCombat },
        Make() with { Player = AttackPlayer.You },
        Make() with { GroupController = new Affected.Target(0) },
        new DeclarationRequirement(DeclarationAction.Block, DurationDef.UntilEndOfTurn,
            Opposite: new Affected.Target(0), EarlierOpposite: true),
        new DeclarationRequirement(DeclarationAction.BeBlocked, DurationDef.UntilEndOfTurn,
            Eligible: ObjectFilter.HasKeyword("Flying")),
    ];
}
