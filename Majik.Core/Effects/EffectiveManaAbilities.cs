using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Effects;

/// <summary>
/// CR 305.6 / 305.7 — derives the effective mana abilities for a permanent
/// after the CR 613 layer system has run.
///
/// Two shapes of land subtype change must be distinguished here:
///
///   * REPLACEMENT (CR 305.7) — a Layer 4 effect sets the basic land types
///     (Blood Moon, Spreading Seas, Conversion). The land has the mana
///     abilities of its new types and keeps abilities granted by effects.
///
///   * ADDITIVE (CR 305.7) — a Layer 4 effect grants a basic land
///     subtype IN ADDITION to existing subtypes (Urborg, Yavimaya). The
///     printed abilities stay; the land additionally gains the mana
///     ability for each newly acquired basic land subtype.
///
/// The continuous effects service identifies effects that set basic land types,
/// including ones that set a land to a subtype it already has.
/// </summary>
public static class EffectiveManaAbilities
{
    /// <summary>
    /// Effective mana abilities for <paramref name="permanent"/>. When
    /// <paramref name="layers"/> is null, returns the printed mana
    /// abilities (the override only fires when the layer system can
    /// actually compute new subtypes). When <paramref name="controller"/>
    /// is null, falls back to the permanent's current controller
    /// (CR 110.2) for synthesizing new basic mana abilities.
    /// </summary>
    public static IReadOnlyList<IManaAbility> For(
        Permanent permanent,
        ContinuousEffectsService? layers,
        Player? controller = null) =>
        For(permanent, layers, controller, allPlayers: null);

    /// <summary>
    /// Layer-aware mana-ability list with optional Damping Sphere awareness.
    /// When <paramref name="allPlayers"/> is supplied and any of those
    /// players controls a Damping Sphere on the battlefield, each returned
    /// ability sourced from a <see cref="Land"/> is wrapped in a
    /// <see cref="DampingSphereCappedManaAbility"/> so any activation
    /// producing two or more mana resolves into a single {C} instead.
    /// Pass null (default) to skip the scan — preserves pre-Damping-Sphere
    /// behaviour for callers that don't have a game-graph handle.
    /// </summary>
    public static IReadOnlyList<IManaAbility> For(
        Permanent permanent,
        ContinuousEffectsService? layers,
        Player? controller,
        IEnumerable<Player>? allPlayers)
    {
        if (permanent == null) throw new ArgumentNullException(nameof(permanent));

        var baseAbilities = ComputeLayered(permanent, layers, controller);
        return DampingSphereCappedManaAbility.WrapIfPresent(baseAbilities, allPlayers);
    }

    private static IReadOnlyList<IManaAbility> ComputeLayered(
        Permanent permanent,
        ContinuousEffectsService? layers,
        Player? controller)
    {
        var loss = layers?.LossOf(permanent);
        var types = layers is not null && loss?.RemovesAll != true
            && layers.EffectiveTypes(permanent).Contains(CardType.Land)
            ? layers.EffectiveSubtypes(permanent)
            : null;

        // CR 305.7: Card.Abilities already leaves only grants after a type-setting
        // effect. New type abilities precede those grants, in the fixed order of the basic land types:
        // a payment names an ability by its place, so the order cannot follow the type set's.
        List<IManaAbility>? result = null;
        var seen = 0;
        var retyped = types is not null && layers!.LosesRulesTextAbilities(permanent);
        if (retyped) AddMissingTypes();

        foreach (var ability in permanent.Abilities)
        {
            if (ability is not IManaAbility mana || loss?.Takes(ability) == true) continue;
            if (layers is not null && mana is ManaAbility { GivenBy: { } basic })
            {
                var bit = 1 << (int)basic;
                if (types?.Contains(basic) != true || (seen & bit) != 0) continue;
                seen |= bit;
            }
            (result ??= []).Add(mana);
        }

        if (types is not null && !retyped) AddMissingTypes();
        return result ?? (IReadOnlyList<IManaAbility>)Array.Empty<IManaAbility>();

        void AddMissingTypes()
        {
            foreach (var basic in BasicLandManaColors.Types)
            {
                if (!types!.Contains(basic)) continue;
                var bit = 1 << (int)basic;
                if ((seen & bit) != 0) continue;
                seen |= bit;
                var owner = controller ?? permanent.Controller ?? permanent.Owner
                    ?? throw new InvalidOperationException($"Cannot derive basic mana for {permanent.Name}: no controller set.");
                (result ??= []).Add(BuildBasicMana(permanent, owner, basic));
            }
        }
    }

    /// <summary>CR 305.6 and 613.1d/f — whether the source still has the ability given by a land type.</summary>
    internal static bool Gives(Permanent permanent, ContinuousEffectsService layers, CardSubtype basic) =>
        MayHaveTypeAbilities(permanent, layers) && layers.EffectiveSubtypes(permanent).Contains(basic);

    private static bool MayHaveTypeAbilities(Permanent permanent, ContinuousEffectsService layers) =>
        layers.EffectiveTypes(permanent).Contains(CardType.Land) && layers.LossOf(permanent)?.RemovesAll != true;

    /// <summary>CR 305.6 — a derived ability's identity is its type on this source (CR 400.7).</summary>
    internal static bool SameAbility(IManaAbility first, IManaAbility second) =>
        ReferenceEquals(first, second)
        || first is ManaAbility { GivenBy: { } basic } && second is ManaAbility { GivenBy: { } other }
            && basic == other && ReferenceEquals(first.Source, second.Source);

    internal static bool AttachPrintedTypes(Permanent land, Player controller)
    {
        var found = false;
        foreach (var type in land.Subtypes)
        {
            if (!BasicLandManaColors.IsBasicLandSubtype(type)) continue;
            found = true;
            if (!land.Abilities.OfType<ManaAbility>().Any(a => a.GivenBy == type))
                land.AddAbility(BuildBasicMana(land, controller, type));
        }
        return found;
    }

    /// <summary>CR 305.6 — the mana ability of one basic land type, on <paramref name="source"/>.</summary>
    internal static ManaAbility BuildBasicMana(Permanent source, Player controller, CardSubtype basic)
    {
        return new ManaAbility(source, controller, BasicOutputs[basic]) { GivenBy = basic };
    }

    private static readonly IReadOnlyDictionary<CardSubtype, ManaCost> BasicOutputs =
        BasicLandManaColors.Map.ToDictionary(pair => pair.Key, pair => ManaCost.Parse(pair.Value));
}
