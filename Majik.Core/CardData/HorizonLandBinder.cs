using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.Core.Primitives;

namespace Majik.Core.CardData;

/// <summary>
/// Builds the draw ability of the Modern Horizons "Horizon Canopy" painless
/// dual cycle (<c>Horizon Canopy</c>, <c>Fiery Islet</c>, <c>Nurturing
/// Peatland</c>, <c>Silent Clearing</c>, <c>Sunbaked Canyon</c>,
/// <c>Waterlogged Grove</c>): "{1}, {T}, Sacrifice this land: Draw a card."
/// Their "{T}, Pay 1 life" mana line is lowered by <see cref="CostedManaLine"/>.
/// </summary>
public static class HorizonLandBinder
{
    /// <summary>
    /// Attach a "{1}, {T}, Sacrifice this land: Draw a card" activated
    /// ability. Costs are wired via <see cref="ManaCostCost"/> +
    /// <see cref="AdditionalCost.Tap"/> + <see cref="AdditionalCost.Sacrifice"/>;
    /// the effect closure removes the top of the controller's library
    /// and moves it to hand (same shape as Vexing Bauble + the JSON-
    /// driven <c>draw_card</c> effect).
    ///
    /// Sacrifice-cost limitation: <see cref="AdditionalCost.Sacrifice"/>
    /// currently records the intent but doesn't route the land to the
    /// graveyard yet (see <c>AdditionalCost.Pay</c> sacrifice TODO).
    /// When the zone-service plumbing lands, this ability will correctly
    /// sacrifice the land before resolution.
    /// </summary>
    public static void AttachSacDraw(Land land, Player controller)
    {
        ArgumentNullException.ThrowIfNull(land);
        ArgumentNullException.ThrowIfNull(controller);

        var costs = new ICost[]
        {
            new ManaCostCost("1"),
            AdditionalCost.Tap(land),
            AdditionalCost.Sacrifice(land),
        };

        var effect = new Effect(
            $"{land.Name}: draw a card",
            // CR 121.1, 614.1a — one draw through the draw primitive: replacements
            // (dredge) apply and an empty library flags the loss (CR 704.5b).
            async rc => await Fx.DrawCardsAsync(rc.YouOf(controller), 1, rc).ConfigureAwait(false));

        land.AddAbility(new ActivatedAbility(
            source: land,
            controller: controller,
            costs: costs,
            effects: new IEffect[] { effect }));
    }
}
