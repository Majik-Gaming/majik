using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 605.1a, 106.1, 602.1. A printed mana ability whose cost is {T}, or mana and {T}: one entry of
/// <paramref name="Outputs"/> is all the mana one activation makes ("{C}{G}" is made together), and more than one entry is a
/// choice, one <see cref="ManaAbility"/> each in printed order. <paramref name="Price"/> is the mana the cost asks beside
/// {T} ("{1}"), null for none. <paramref name="DamageToController"/> is damage from the source during resolution
/// (CR 120, 605.3b). The definition families support a mana price or a damage rider on a line. With a
/// <paramref name="Set"/> the line is "{T}: Add one mana of …" of a set read from the game (<see cref="OutputSetMana"/>,
/// CR 106.7): it prints no mana of its own, so <paramref name="Outputs"/> is empty, and it has no price,
/// damage rider or spending restriction.
/// A <paramref name="Rider"/> is what happens when the mana the line adds is spent (CR 106.6a): each unit it makes
/// carries it. <paramref name="SpendOnly"/> restricts the fixed outputs to casting a creature spell of a named
/// creature type (CR 106.4).
/// </summary>
public sealed record TapManaDef(Seq<string> Outputs, CostDef.Mana? Price = null, int DamageToController = 0,
    ManaOutputSet? Set = null, ManaRiderDef? Rider = null, CostSpellFilter? SpendOnly = null) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(DamageToController);
        if (Price is not null && DamageToController != 0)
            throw new InvalidOperationException("A tap mana frame cannot combine a mana price and a damage rider.");

        if (Set is not null)
        {
            if (Outputs.Count > 0 || Price is not null || DamageToController != 0 || SpendOnly is not null)
                throw new InvalidOperationException("A tap mana frame of a set cannot carry a printed output, price, damage rider or spending restriction.");
            foreach (var ability in OutputSetMana.Abilities((Permanent)context.Card, context.Owner, Set, Rider)) context.Add(ability);
            return;
        }

        var price = Price is null ? null : ManaCost.Parse(Price.Cost);
        var damage = DamageToController > 0 ? ManaAbilityCosts.DealsDamage(DamageToController) : null;
        var rider = Rider?.Build((Permanent)context.Card);
        var restriction = SpendOnly is { } filter ? SpendRestriction.ForCreatureSpell(filter) : null;
        foreach (var output in Outputs)
        {
            var mana = ManaCost.Parse(output);
            var ability = price is not null ? ManaAbility.ForManaAndTap((Permanent)context.Card, context.Owner, mana, price)
                : damage is not null ? new ManaAbility(context.Card, context.Owner, mana, canActivateCheck: null, damage)
                : new ManaAbility(context.Card, context.Owner, mana);
            ability.Rider = rider;
            if (restriction is not null) ability.RestrictSpending(restriction);
            context.Add(ability);
        }
    }
}
