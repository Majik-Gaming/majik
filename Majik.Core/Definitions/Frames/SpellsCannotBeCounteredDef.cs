using Majik.Core.Cards;
using Majik.Core.Rules;

namespace Majik.Core.Definitions;

/// <summary>
/// "[Kind] spells [you control] can't be countered." on a permanent (CR 101.2, 604.1, 611.3a): a static ability, so it
/// holds while the permanent is on the battlefield and has it. The engine asks as
/// something would counter it (<see cref="CounterRules.CanBeCountered"/>).
/// </summary>
/// <param name="Filter">The spells covered. Only the filters that read the spell alone are accepted; the spell is read
/// as it is on the stack, so an Adventure of a creature card is no creature spell (CR 716.3b).</param>
/// <param name="YoursOnly">"You control": only its controller's spells (CR 109.5).</param>
public sealed record SpellsCannotBeCounteredDef(CostSpellFilter Filter, bool YoursOnly) : FrameDef
{
    /// <summary>Whether the effect also protects activated and triggered abilities on the stack (CR 101.2, 701.6a).</summary>
    public bool IncludesAbilities { get; init; }

    internal override void Materialize(FrameBuildContext context)
    {
        ArgumentNullException.ThrowIfNull(Filter);
        if (!StaticSpellKeywordGrantDef.ReadsTheSpellAlone(Filter))
            throw new NotSupportedException($"A protection from counters reads the spell alone: {Filter}");
        context.Add(new SpellsCannotBeCounteredAbility((Permanent)context.Card, this));
    }
}
