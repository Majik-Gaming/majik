using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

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

    /// <summary>CR 202.3. An inclusive bound is a comparison, including at int.MaxValue.</summary>
    internal static EffectCast WithoutPayingUpTo(int maximum) =>
        new() { WithoutPayingManaCost = true, ManaValueAtMost = maximum };

    internal EffectCast OfKinds(ResolvingSpellKinds kinds) => this with { Kinds = kinds };

    internal EffectCast WithTokenFallback(EffectDef.CreateCreatureTokens? token) =>
        this with { TokenFallback = token };

    internal EffectCast ForHandObject(ObjectRef card) => this with { HandObject = card };

    /// <summary>The cast suspend gives (CR 702.62a).</summary>
    public static EffectCast FromSuspend => new() { WithoutPayingManaCost = true, Suspend = true };

    /// <summary>"Its owner may cast it by paying [cost] rather than paying its mana
    /// cost" (madness, CR 702.35a, 118.9).</summary>
    internal static EffectCast ForMadness(ValueObjects.ManaCost cost) =>
        new() { Price = new Costs.MadnessAlternativeCost(cost) };

    /// <summary>The alternative cost the effect offers, and the only way it casts
    /// the card; null when the effect names none.</summary>
    internal Costs.IAlternativeCost? Price { get; private init; }

    /// <summary>For a defeated Siege, offer only the back face and waive the mana cost (CR 310.12b, 712.8a).</summary>
    public static EffectCast TransformedWithoutPaying => new() { WithoutPayingManaCost = true, Transformed = true };

    internal EffectCast ForLibrarySelection(HiddenZoneReveals.Scope scope) => this with { LibrarySelection = scope };

    /// <summary>CR 608.2g, 400.7. This resolution authorizes one shown object in the caster's library.</summary>
    internal EffectCast ForRevealedLibraryObject(ObjectRef card) => this with { RevealedLibraryObject = card };

    /// <summary>CR 400.7, 608.2g. Restrict this permission to the offered exile incarnation.</summary>
    internal EffectCast ForExiledObject(ObjectRef card) => this with { ExiledObject = card };

    internal ObjectRef? ExiledObject { get; private init; }
    internal ObjectRef? HandObject { get; private init; }
    internal EffectDef.CreateCreatureTokens? TokenFallback { get; private init; }
    internal ObjectRef? RevealedLibraryObject { get; private init; }
    internal HiddenZoneReveals.Scope? LibrarySelection { get; private init; }
    internal ResolvingSpellKinds Kinds { get; private init; }
    internal int? ManaValueAtMost { get; private init; }
    public bool WithoutPayingManaCost { get; private init; }

    public bool Transformed { get; private init; }

    public int? ManaValueBelow { get; private init; }

    public bool Suspend { get; private init; }
}

/// <summary>The spell types an effect allows. Match any listed type on the proposed way to cast.</summary>
[Flags]
internal enum ResolvingSpellKinds : uint
{
    Any = 0,
    Artifact = 1u << (int)CardType.Artifact,
    Creature = 1u << (int)CardType.Creature,
    Enchantment = 1u << (int)CardType.Enchantment,
    Instant = 1u << (int)CardType.Instant,
    Land = 1u << (int)CardType.Land,
    Planeswalker = 1u << (int)CardType.Planeswalker,
    Sorcery = 1u << (int)CardType.Sorcery,
    Kindred = 1u << (int)CardType.Kindred,
    Battle = 1u << (int)CardType.Battle,
}
