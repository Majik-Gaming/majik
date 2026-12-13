using Majik.Core.Costs;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

// Only the alternatives supported by the shared calculation are expressible.
public enum ModifierLifetime { Battlefield }
public enum AffectedCaster { Any, Controller }
public enum CostCondition { OutsideCastersTurn, Always }
public enum CostOperation { Increase, Reduce }

/// <summary>One printed cost adjustment (CR 601.2f, 118.7). The frame contains
/// only values. Each occurrence is bound separately, including on copies (CR 707.2).</summary>
public sealed record CostModifierDef(
    ModifierLifetime Lifetime,
    AffectedCaster Caster,
    CostCondition Condition,
    CostOperation Operation,
    int Generic,
    CostSpellFilter? Filter = null) : FrameDef
{
    internal bool EachSpell { get; init; }

    internal override void Materialize(FrameBuildContext context)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Generic);
        if (Lifetime != ModifierLifetime.Battlefield || (Caster, Condition, Operation, Filter) is not
            ((AffectedCaster.Any, CostCondition.OutsideCastersTurn, CostOperation.Increase, null)
            or (AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, not null)))
            throw new NotSupportedException($"Unsupported cost modifier: {this}");
        context.Add(new CostModifierAbility(this));
    }

    // CR 109.5. "You" refers to the controller of the source now.
    internal bool Applies(in CostModifierContext context, ref IReadOnlySet<ManaColor>? colors) => Condition switch
    {
        CostCondition.OutsideCastersTurn => !ReferenceEquals(context.Caster, context.RequireActivePlayer()),
        CostCondition.Always => ReferenceEquals(context.Caster, context.Source.Controller)
            && Filter!.Matches(context.Spell, ref colors),
        _ => throw new NotSupportedException($"Unsupported cost condition: {Condition}"),
    };
}
