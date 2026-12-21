using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

/// <summary>CR 702.175a–b. One printed mana payment linked to this entrant's own trigger.</summary>
internal sealed record PrintedOffspringDef(CostDef.Mana Price) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        if (context.Card is not Permanent bearer || PrintedOffspringFamily.ReadMana(Price.Cost) is not { } cost)
            throw new NotSupportedException("Printed Offspring requires a permanent and a fixed mana cost.");

        var payment = new OffspringPayment(context.PrintedSourceName, 0, cost);
        context.PrintedOffspring(payment);
        context.AddMarker(new KeywordAbility(OffspringAbility.Keyword, bearer, context.Owner)
            { Parameter = Price.Cost });
        context.Add(OffspringAbility.Build(bearer, context.Owner, payment, restored: null));
    }
}
