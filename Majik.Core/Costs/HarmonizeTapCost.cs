using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 702.180a-b — as a harmonize spell is cast, its caster may tap one untapped
/// creature they control as part of the total cost: the spell costs that much
/// less generic mana, the creature's power as the total is determined
/// (CR 601.2f), never less than zero. A creature with summoning sickness may be
/// tapped (CR 302.6 is about {T} and attacking). A creature tapped this way pays
/// no mana (<see cref="Game.CastSpend"/>).
/// </summary>
public sealed class HarmonizeTapCost : IReducesTotalCost
{
    // CR 400.7 — a mana ability activated after the choice can make the creature
    // leave and return as an object nobody chose.
    private readonly ObjectPayment.Nomination _chosenObject;

    /// <summary>The spell being cast.</summary>
    public ICard Source { get; }

    /// <summary>The creature to tap, or null when the caster declines.</summary>
    public Permanent? Creature { get; }

    public HarmonizeTapCost(ICard source, Permanent? creature)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        Creature = creature;
        _chosenObject = new(creature is null ? [] : [creature]);
    }

    public int ReductionAmount => Creature is null ? 0 : Math.Max(0, Creature.GetEffectivePower());

    public string Description => Creature is null ? "Harmonize" : $"Harmonize — tap {Creature.Name}";

    public bool CanPay(Player caster) =>
        Creature is null
        || caster is not null && _chosenObject.IsCurrent && Eligible(Creature, caster);

    public bool Pay(Player caster)
    {
        if (!CanPay(caster)) return false;
        if (Creature is not null) Majik.Core.Primitives.Fx.Tap(Creature, caster, asCost: true);
        return true;
    }

    /// <summary>The creatures <paramref name="caster"/> could tap, in the order a
    /// bot prefers them: the most generic mana taken off
    /// <paramref name="genericToReduce"/> (null: no limit, an {X} cost), then the
    /// lowest power, then the lowest mana value.</summary>
    internal static IReadOnlyList<Permanent> Candidates(Player caster, int? genericToReduce) =>
        caster.Zones.Battlefield.GetCards()
            .Creatures()
            .Where(c => Eligible(c, caster))
            .OrderByDescending(c => Math.Min(Math.Max(0, c.GetEffectivePower()), genericToReduce ?? int.MaxValue))
            .ThenBy(c => c.GetEffectivePower())
            .ThenBy(c => ValueObjects.ManaCost.Parse(c.ManaCost ?? "").TotalValue)
            .ToList();

    private static bool Eligible(Permanent creature, Player caster) =>
        creature.Zone == ZoneType.Battlefield && ReferenceEquals(creature.Controller, caster)
        && creature.IsEffectivelyCreature() && !creature.IsTapped;
}
