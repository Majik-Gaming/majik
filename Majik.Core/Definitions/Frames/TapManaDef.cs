using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 605.1a, 106.1, 602.1. A printed mana ability whose cost is {T}, or mana and {T}: one entry of
/// <paramref name="Outputs"/> is all the mana one activation makes ("{C}{G}" is made together), and more than one entry is a
/// choice, one <see cref="ManaAbility"/> each in printed order. <paramref name="Price"/> is the mana the cost asks beside
/// {T} ("{1}"), null for none. <paramref name="DamageToController"/> is damage from the source during resolution
/// (CR 120, 605.3b). The definition families support a mana price or a damage rider on a line.
/// </summary>
public sealed record TapManaDef(Seq<string> Outputs, CostDef.Mana? Price = null, int DamageToController = 0) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(DamageToController);
        if (Price is not null && DamageToController != 0)
            throw new InvalidOperationException("A tap mana frame cannot combine a mana price and a damage rider.");

        var price = Price is null ? null : ManaCost.Parse(Price.Cost);
        var damage = DamageToController > 0 ? ManaAbilityCosts.DealsDamage(DamageToController) : null;
        foreach (var output in Outputs)
        {
            var mana = ManaCost.Parse(output);
            context.Add(price is not null ? ManaAbility.ForManaAndTap((Permanent)context.Card, context.Owner, mana, price)
                : damage is not null ? new ManaAbility(context.Card, context.Owner, mana, canActivateCheck: null, damage)
                : new ManaAbility(context.Card, context.Owner, mana));
        }
    }
}
