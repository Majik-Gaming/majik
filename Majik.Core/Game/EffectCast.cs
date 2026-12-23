using Majik.Core.Cards;

namespace Majik.Core.Game;

/// <summary>
/// CR 608.2g — a cast an effect makes while it resolves, and what the effect
/// says about it. Everything else about the cast is as for any other: the steps
/// of CR 601.2 and their judges. The card's timing does not apply.
/// </summary>
public sealed record EffectCast
{
    private EffectCast() { }

    /// <summary>"You may cast the copy" (CR 707.12): the card's costs are paid.</summary>
    public static EffectCast PayingItsCosts => new();

    /// <summary>Cast without paying its mana cost (CR 118.9), for a spell with
    /// a mana value below <paramref name="manaValueBelow"/> if given (cascade,
    /// CR 702.85a).</summary>
    public static EffectCast WithoutPaying(int? manaValueBelow = null) =>
        new() { WithoutPayingManaCost = true, ManaValueBelow = manaValueBelow };

    /// <summary>The cast suspend gives (CR 702.62a).</summary>
    public static EffectCast FromSuspend => new() { WithoutPayingManaCost = true, Suspend = true };

    /// <summary>"Its owner may cast it by paying [cost] rather than paying its mana
    /// cost" (madness, CR 702.35a, 118.9).</summary>
    internal static EffectCast ForMadness(ValueObjects.ManaCost cost) =>
        new() { Price = new Costs.MadnessAlternativeCost(cost) };

    /// <summary>The alternative cost the effect offers, and the only way it casts
    /// the card; null when the effect names none.</summary>
    internal Costs.IAlternativeCost? Price { get; private init; }

    /// <summary>"You may cast it transformed without paying its mana cost" (CR 310.11b,
    /// 712.11a): only the back face is offered.</summary>
    public static EffectCast TransformedWithoutPaying => new() { WithoutPayingManaCost = true, Transformed = true };

    /// <summary>CR 608.2g, 400.7. This resolution authorizes one revealed object in the caster's library.</summary>
    internal static EffectCast WithoutPayingFromRevealedLibrary(ObjectRef card, int? manaValueBelow) =>
        new() { WithoutPayingManaCost = true, ManaValueBelow = manaValueBelow, RevealedLibraryObject = card };

    /// <summary>CR 400.7, 608.2g. Restrict this permission to the offered exile incarnation.</summary>
    internal EffectCast ForExiledObject(ObjectRef card) => this with { ExiledObject = card };

    internal ObjectRef? ExiledObject { get; private init; }
    internal ObjectRef? RevealedLibraryObject { get; private init; }
    public bool WithoutPayingManaCost { get; private init; }

    public bool Transformed { get; private init; }

    public int? ManaValueBelow { get; private init; }

    public bool Suspend { get; private init; }
}
