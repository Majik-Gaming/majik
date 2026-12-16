using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 605.1a, 106.1, 602.1. A printed mana ability whose cost is {T}, or mana and {T}: one entry of
/// <paramref name="Outputs"/> is all the mana one activation makes ("{C}{G}" is made together), and more than one entry is a
/// choice, one <see cref="ManaAbility"/> each in printed order. <paramref name="Price"/> is the mana the cost asks beside
/// {T} ("{1}"), null for none. The one record of the shape, for a generated card (the tap-for-mana families) and a printed
/// transform face.
/// </summary>
public sealed record TapManaDef(Seq<string> Outputs, CostDef.Mana? Price = null) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        var price = Price is null ? null : ManaCost.Parse(Price.Cost);
        foreach (var output in Outputs)
        {
            var mana = ManaCost.Parse(output);
            context.Add(price is null
                ? new ManaAbility(context.Card, context.Owner, mana)
                : ManaAbility.ForManaAndTap((Permanent)context.Card, context.Owner, mana, price));
        }
    }
}
