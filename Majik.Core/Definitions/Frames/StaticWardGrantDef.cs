using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 613.1f, 702.21a and 717.2a. A live group has ward at the printed generic price.</summary>
public sealed record StaticWardGrantDef(ObjectFilter Group, int Price) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Price);
        context.WhileOnBattlefield(this, source => [AbilityEffects.PermanentsHave(source, Group, GrantedAbility.Ward(Price))],
            requireAbility: true, inASection: true);
    }

    internal override string? SourceIn(DefinitionSourceWriter writer) =>
        writer.Filter(Group) is { } group ? $"new StaticWardGrantDef({group}, {DefinitionLiterals.Number(Price)})" : null;
}
