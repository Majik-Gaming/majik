using Majik.Core.Costs;

namespace Majik.Core.Definitions;

// Only the alternatives supported by the shared calculation are expressible.
public enum ModifierLifetime { Battlefield }
public enum AffectedCaster { Any }
public enum CostCondition { OutsideCastersTurn }
public enum CostOperation { Increase }

/// <summary>One printed cost adjustment (CR 601.2f, 118.7). The frame contains
/// only values. Each occurrence is bound separately, including on copies (CR 707.2).</summary>
public sealed record CostModifierDef(
    ModifierLifetime Lifetime,
    AffectedCaster Caster,
    CostCondition Condition,
    CostOperation Operation,
    int Generic) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Generic);
        if (Lifetime != ModifierLifetime.Battlefield || Caster != AffectedCaster.Any || Operation != CostOperation.Increase)
            throw new NotSupportedException($"Unsupported cost modifier: {this}");
        context.Add(new CostModifierAbility(this));
    }

    internal bool Applies(in CostModifierContext context) => Condition switch
    {
        CostCondition.OutsideCastersTurn => !ReferenceEquals(context.Caster, context.RequireActivePlayer()),
        _ => throw new NotSupportedException($"Unsupported cost condition: {Condition}"),
    };
}
