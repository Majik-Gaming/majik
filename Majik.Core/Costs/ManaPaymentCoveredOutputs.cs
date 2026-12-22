using Majik.Core.Abilities;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// CR 601.2g, 605.3a, 106.4, 107.4b — a choice of which sources to use need
/// not try an output that another ability of the same source, for the same
/// cost, pays everything it pays. A mana type that neither the cost nor a
/// price names only pays generic, so any mana does what it does. A Treasure
/// given two mana of one color beside its own one mana (CR 605.1a, 613.1f) is
/// tried for two of each named color, or for one pair when none is named.
/// </summary>
public sealed partial class ManaPaymentResolver
{
    private static readonly AsyncLocal<bool> CoveredOutputsTried = new();

    /// <summary>Tests only: activate the covered outputs too, on the current
    /// flow until disposed, to compare the answers.</summary>
    internal static IDisposable WithCoveredOutputs()
    {
        var previous = CoveredOutputsTried.Value;
        CoveredOutputsTried.Value = true;
        return new Restore(() => CoveredOutputsTried.Value = previous);
    }

    /// <summary>
    /// The abilities of <paramref name="groups"/> the search need not activate.
    /// The groups keep them, so equal tokens still compare equal. Only for an
    /// answer that is the set of sources: activating the covering ability in
    /// place of the other leaves the same sources spent and a pool that pays
    /// all the other's did, so each set of sources that pays still does. The
    /// payment made from that set chooses its own outputs. Nothing is left out
    /// while anything could ask what mana is in the pool, or what was added.
    /// </summary>
    private static HashSet<IManaAbility> CoveredOutputs(SourceGroup[] groups, ManaCost cost, OpeningReads? openingReads)
    {
        var covered = new HashSet<IManaAbility>(ReferenceEqualityComparer.Instance);
        if (NoGrouping || CoveredOutputsTried.Value || !groups.Any(group => !group.Repeated && group.Abilities.Count > 1)) return covered;
        var payer = groups[0].Abilities[0].Controller;
        if (payer.Game is not { } game || game.Services.Triggers.HasManaAdded
            || game.Services.Replacements.Has<Effects.ManaAddition>()
            || !ExchangeableTokens.NothingReadsThePool(game, groups, openingReads))
            return covered;
        var apart = KeptApart(cost, groups.SelectMany(group => group.Abilities)
            .Where(a => a.ExtraCost?.Mana is not null).Select(a => a.ExtraCost!.Mana!.ForPaymentBy(a.Controller)));
        foreach (var group in groups)
        {
            if (group.Repeated || group.Abilities.Count < 2) continue;
            // Of two that cover each other, the first stays.
            for (var at = 0; at < group.Abilities.Count; at++)
                for (var i = 0; i < group.Abilities.Count; i++)
                    if (i != at && Covers(group.Abilities[i], group.Abilities[at])
                        && (i < at || !Covers(group.Abilities[at], group.Abilities[i])))
                    {
                        covered.Add(group.Abilities[at]);
                        break;
                    }
        }
        return covered;

        bool Covers(IManaAbility one, IManaAbility other)
        {
            if (one.TapsAsCost != other.TapsAsCost
                || one.CostSacrificesOnlyItsSource != other.CostSacrificesOnlyItsSource
                || !OnlyUsesItsSource(one) || !OnlyUsesItsSource(other)
                || ManaPaymentState.ReasonFor(one) != ManaPaymentState.ReasonFor(other))
                return false;
            var left = new List<ManaUnit>(ProjectedManaAbility.UnitsOf(one));
            // A named type needs its own unit; the rest take any that is left.
            foreach (var unit in ProjectedManaAbility.UnitsOf(other).OrderByDescending(unit => Named(unit.Color)))
            {
                var at = left.IndexOf(unit);
                if (at < 0 && !Named(unit.Color)) at = left.FindIndex(held => SameButType(held, unit));
                if (at < 0) return false;
                left.RemoveAt(at);
            }
            return true;
        }

        bool Named(ManaColor type) => apart[Array.IndexOf(ManaTypes, type)];

        static bool SameButType(ManaUnit held, ManaUnit unit) => unit == new ManaUnit(
            unit.Color, held.Source, held.Restriction, held.Rider, held.Lasts)
        {
            Snow = held.Snow,
            Treasure = held.Treasure,
        };

        // Its whole cost is its source, and what it adds is known now.
        bool OnlyUsesItsSource(IManaAbility ability) => ability.ExtraCost is null
            && (!ability.CostSacrificesOrDiscards || ability.CostSacrificesOnlyItsSource)
            && !ManaPaymentState.IsOpaque(ability) && !ManaPaymentState.HasOpaqueRead(ability)
            && !ManaPaymentState.HasTriggeredDamage(ability) && !ManaPaymentState.MayRepeat(ability)
            && ability is not ProjectedManaAbility { ActivationPayment: not null }
            && ability is not ProjectedManaAbility { CostObjects: not null }
            && ManaPaymentState.BaseAbility(ability) is ManaAbility { PostCostOutput: null, OnceEachTurnLine: null } mana
            && (mana.ConditionRead is null || openingReads?.Condition(ability) == true)
            && (!ManaPaymentState.HasVariableOutput(ability) || openingReads?.FixedOutput(ability) == true);
    }
}
