using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Effects;

/// <summary>
/// CR 613.1e, 105.3 — the engine's colour-changing effects, each a
/// <see cref="ContinuousEffectDef"/> (structural step 6.7, #4589). Setting
/// colours replaces the ones the object had; adding keeps them.
/// </summary>
public static class ColorEffects
{
    private static readonly ManaColor[] AllFive =
        [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];

    internal static LayerPart.Color SetAllColors { get; } = new(ColorChange.Set(AllFive));

    /// <summary>"Becomes [colours]", of the effect a resolving ability creates on
    /// the object itself (a manland's animation, CR 611.2).</summary>
    public static DefinedEffect BecomesColors(
        Permanent target, IEnumerable<ManaColor> colors, bool untilEndOfTurn = true)
    {
        return BecomesColors(target, Change(colors, inAddition: false),
            untilEndOfTurn ? DurationDef.UntilEndOfTurn : DurationDef.Indefinite);
    }

    internal static LayerPart.Color Change(IEnumerable<ManaColor> colors, bool inAddition) =>
        new(inAddition ? ColorChange.Add(Colours(colors)) : ColorChange.Set(Colours(colors)));

    internal static DefinedEffect BecomesColors(Permanent target, LayerPart.Color part, DurationDef duration) =>
        new(new ContinuousEffectDef(Selector.Source, [part], duration),
            Layer.Color, target, fromItself: true, whileOnBattlefield: true);

    /// <summary>"[Objects] are [colours]"; no colours makes them colourless.</summary>
    public static DefinedStaticEffect SetColors(Permanent source, Selector affects, IEnumerable<ManaColor> colors) =>
        Static(source, affects, Set(colors));

    /// <summary>"[Objects] are all colors".</summary>
    public static DefinedStaticEffect AllColors(Permanent source, Selector affects) =>
        Static(source, affects, SetAllColors);

    /// <summary>"[Objects] are [colours] in addition to their other colors".</summary>
    public static DefinedStaticEffect AddColors(Permanent source, Selector affects, IEnumerable<ManaColor> colors) =>
        Static(source, affects, new LayerPart.Color(ColorChange.Add(Colours(colors))));

    private static LayerPart Set(IEnumerable<ManaColor> colors) =>
        new LayerPart.Color(ColorChange.Set(Colours(colors)));

    /// <summary>CR 105.1 — generic and colourless mana are not colours.</summary>
    private static ManaColor[] Colours(IEnumerable<ManaColor> colors)
    {
        ArgumentNullException.ThrowIfNull(colors);
        return colors.Where(c => c != ManaColor.Generic && c != ManaColor.Colorless).Distinct().ToArray();
    }

    private static DefinedStaticEffect Static(Permanent source, Selector affects, LayerPart part) =>
        new(ContinuousEffectDef.Of(affects, part), Layer.Color,
            source ?? throw new ArgumentNullException(nameof(source)));
}
