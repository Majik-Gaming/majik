using Majik.Core.Costs;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

// Only the alternatives supported by the shared calculation are expressible.
public enum ModifierLifetime { Battlefield, ThisSpell }
public enum AffectedCaster { Any, Controller }
public enum CostCondition { OutsideCastersTurn, Always }
public enum CostOperation { Increase, Reduce }
internal enum CostKeyword { None, Affinity, Undaunted }

/// <summary>One printed cost adjustment (CR 601.2f, 118.7). The frame contains
/// only values. Each occurrence is bound separately, including on copies (CR 707.2).</summary>
public sealed record CostModifierDef(
    ModifierLifetime Lifetime,
    AffectedCaster Caster,
    CostCondition Condition,
    CostOperation Operation,
    int Generic,
    CostSpellFilter? Filter = null,
    CostAmount? Amount = null) : FrameDef
{
    internal CostKeyword PrintedKeyword { get; init; }
    internal bool EachSpell { get; init; }

    internal override void Materialize(FrameBuildContext context)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Generic);
        if ((Lifetime, Caster, Condition, Operation, Filter, Amount) is not
            ((ModifierLifetime.Battlefield, AffectedCaster.Any, CostCondition.OutsideCastersTurn, CostOperation.Increase, null, null)
            or (ModifierLifetime.Battlefield, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, not null, null)
            or (ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, null, not null)))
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
