using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>
/// A creature's own size, counted from the game: "power and toughness are each equal to ..." and "power is equal to ..."
/// (CR 208.2a, 604.3). It works in every zone and is read each time the size is (CR 613.4a).
/// </summary>
/// <param name="Power">The count that is its power, or null when the card prints that number.</param>
/// <param name="Toughness">The count that is its toughness, or null when the card prints that number.</param>
public sealed record CountedPowerToughnessDef(Quantity? Power, Quantity? Toughness) : FrameDef
{
    internal override bool DefinesPowerToughness => true;

    internal override bool DefinesPower => Power is not null;

    internal override bool DefinesToughness => Toughness is not null;

    internal override void Materialize(FrameBuildContext context) => context.DefinePowerToughness(Bind);

    internal CharacteristicPowerToughness Bind()
    {
        var power = Power;
        var toughness = Toughness;
        return new CharacteristicPowerToughness(
            power is null ? null : context => context.Read(power),
            toughness is null ? null : context => context.Read(toughness))
        {
            // CR 707.10. A copy of the spell shares the card, so a count that asks nothing of a source is read for the copy.
            SourceIndependentCount = power == toughness && power is Quantity.CountOf { Selector: ZoneSelector zone } count
                && LiveDefinition.NeedsNoSource(zone.Filter) ? count : null,
            Formula = new PtFormula(power, toughness),
        };
    }
}
