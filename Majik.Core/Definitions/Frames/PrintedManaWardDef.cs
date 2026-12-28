using Majik.Core.Abilities;
using Majik.Core.CardData.Parsing;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>One instance of a permanent's printed ward (CR 702.21a).</summary>
internal sealed record PrintedManaWardDef(CostDef.Mana Price) : FrameDef
{
    internal const string WardKeyword = "Ward";

    internal static PrintedManaWardDef? Read(PrintedKeyword keyword) =>
        keyword is { Name: WardKeyword, Parameter: { } cost } && ManaCostFamily.IsFixedCost(cost)
            ? new(new CostDef.Mana(cost))
            : null;

    internal TriggeredAbility Build(Permanent bearer, Player controller) =>
        WardTriggerWiring.Build(new WardEffect(bearer, ManaCost.Parse(Price.Cost)), controller);

    internal KeywordAbility Marker(Permanent bearer, Player controller)
    {
        int? number = int.TryParse(Price.Cost.AsSpan(1, Price.Cost.Length - 2), out var generic) ? generic : null;
        return new KeywordAbility(WardKeyword, bearer, controller, number) { Parameter = Price.Cost };
    }

    internal override void Materialize(FrameBuildContext context)
    {
        if (context.Card is not Permanent bearer || !ManaCostFamily.IsFixedCost(Price.Cost))
            throw new NotSupportedException("Printed ward requires a permanent and a fixed mana cost.");

        context.AddMarker(Marker(bearer, context.Owner));
        context.Add(Build(bearer, context.Owner));
    }
}
