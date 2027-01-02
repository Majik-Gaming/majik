using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The closed list of costs an <see cref="ActivatedLineFamily"/> claims (CR 602.2b, 601.2h). A cost is one row here with
/// its games, and nothing else: the reading is the grammar's cost readers, the C# <see cref="ActivationCostSource"/>'s
/// and the payment the engine's. A cost with no row leaves the line unread.
/// </summary>
internal static class ActivationCostRows
{
    internal static bool IsFixedMana(CostDef cost) => cost is CostDef.Mana mana && ManaCostFamily.IsFixedCost(mana.Cost);

    internal static readonly IReadOnlyList<ActivationCostRow> All =
    [
        // Fixed mana, hybrid included. An {X} cost has no row (CR 107.3a).
        new("mana", IsFixedMana),
        new("tap", static cost => cost is CostDef.TapSelf),
        new("sacrifice-source", static cost => cost is CostDef.SacrificeSelf),
        // One permanent of a printed noun: "a creature" may be the source, "another creature" may not (CR 701.21a).
        new("sacrifice", static cost => cost is CostDef.Sacrifice { Count: 1, Group: null } sacrifice
            && !IsAnotherNontokenCreature(sacrifice) && !SacrificeCostFamily.IsTypedToken(sacrifice)),
    ];

    // CR 111.1, 701.21a. The return frame pays this noun in its games.
    internal static readonly ActivationCostRow AnotherNontokenCreature = new("sacrifice-another-nontoken-creature", IsAnotherNontokenCreature);

    private static bool IsAnotherNontokenCreature(CostDef cost) => cost is CostDef.Sacrifice
        {
            Count: 1, Group: null,
            Filter: ObjectFilter.And
            {
                A: ObjectFilter.And
                {
                    A: ObjectFilter.HasCardType { Type: CardType.Creature },
                    B: ObjectFilter.Not { A: ObjectFilter.IsAToken },
                },
                B: ObjectFilter.NotTheSource,
            },
        };

    // CR 205.3g, 701.21a. The subtype is enough, including on a nontoken artifact.
    internal static readonly ActivationCostRow Treasure = new("sacrifice-treasure", static cost =>
        cost is CostDef.Sacrifice { Count: 1, Group: null, Filter: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Treasure } });

    /// <summary>The further costs of <see cref="TargetedRemovalActivationFamily"/> and
    /// <see cref="TargetedDamageActivationFamily"/>, whose games pay them. A family takes
    /// them by naming this list: the others' games do not pay these costs yet, so they claim no line for them. Paying life
    /// has no row: no line the family reads pays it.</summary>
    internal static readonly IReadOnlyList<ActivationCostRow> Further =
    [
        // One card of the payer's choice; a card of a named kind has no row (CR 701.9a).
        new("discard", static cost => cost is CostDef.Discard { Count: 1, Filter: null, Group: null }),
        new("remove-counters", static cost => cost is CostDef.RemoveCounters),
    ];

    // CR 701.68b, 602.2b. The activating player chooses a creature that can receive the counters.
    internal static readonly ActivationCostRow Blight = new("blight", static cost =>
        cost is CostDef.PutCounters { Blights: true });

    // CR 119.4. A fixed life payment is admitted where both the cost and the instruction have a game.
    internal static readonly ActivationCostRow Life = new("life", static cost => cost is CostDef.Life { Amount: > 0 });

    // CR 118.3, 602.2b. The source is exiled as the cost: the simple and joined frames' games pay it.
    internal static readonly ActivationCostRow ExileSelf = new("exile-source", static cost => cost is CostDef.ExileSelf);

    // CR 701.9a, 602.2b. The hand frame pays with the source itself.
    internal static readonly ActivationCostRow DiscardSelf = new("discard-self", static cost => cost is CostDef.DiscardSelf);

    /// <summary>Putting markers on the source is a cost only in the frames proved for it (CR 118.11, 602.2b).</summary>
    internal static readonly ActivationCostRow Placement = new("put-counters", static cost =>
        cost is CostDef.PutCounters put && PutSourceCountersCostFamily.Counters(put) is not null);

    /// <summary>The costs whose objects are counted, which <see cref="SimpleActivationFamily"/>'s games pay. Each permanent
    /// pays one part once (CR 118.3).</summary>
    internal static readonly IReadOnlyList<ActivationCostRow> Counted =
    [
        // Not {T}: a creature that just arrived may be tapped (CR 302.6).
        new("tap-permanents", static cost => cost is CostDef.TapPermanents),
        new("sacrifice-several", static cost => cost is CostDef.Sacrifice { Count: > 1, Group: null }),
        new("return-permanents", static cost => cost is CostDef.ReturnPermanents { OrdinaryPrice: true }),
    ];

    /// <summary>A mana cost with one {X} (CR 107.3a), for an instruction that uses the announced X: only
    /// <see cref="TargetedDamageActivationFamily"/> takes it.</summary>
    internal static readonly IReadOnlyList<ActivationCostRow> AnnouncedMana =
    [
        new("mana-x", static cost => cost is CostDef.Mana mana && ManaCostFamily.IsCost(mana.Cost)
            && mana.Cost.IndexOf("{X}", StringComparison.Ordinal) is var at and >= 0
            && at == mana.Cost.LastIndexOf("{X}", StringComparison.Ordinal)),
    ];

    /// <summary>Several permanents sacrificed or returned at once: a family whose games do not pay such a cost refuses
    /// the line, whatever its readers read.</summary>
    internal static bool SacrificesSeveralOrReturns(CostDef cost) =>
        cost is CostDef.Sacrifice { Count: > 1 } or CostDef.ReturnPermanents;

    internal static bool Accepts(CostDef cost) => Accepts(All, cost);

    internal static bool Accepts(IReadOnlyList<ActivationCostRow> rows, CostDef cost)
    {
        foreach (var row in rows)
            if (row.Accepts(cost)) return true;
        return false;
    }
}

/// <summary>One cost an activated line may be paid with: its name and the exact cost records it stands for.</summary>
internal sealed record ActivationCostRow(string Name, Func<CostDef, bool> Accepts);
