using Majik.Core.Abilities;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>How the line says who taps and who adds. The last two behave the same: the player who taps the permanent
/// adds the mana (CR 106.12, 605.4a).</summary>
internal enum TapWording
{
    /// <summary>"Whenever you tap a ... for mana, add ...": only its controller's taps (CR 109.5).</summary>
    YouTap,

    /// <summary>"Whenever a player taps a ... for mana, that player adds ...".</summary>
    APlayerTaps,

    /// <summary>"Whenever a ... is tapped for mana, its controller adds ...".</summary>
    IsTapped,
}

/// <summary>CR 605.1b, 605.4a, 106.12a: a triggered mana ability that triggers on a permanent being tapped for mana
/// and resolves at once.</summary>
/// <param name="What">The tapped permanent: card types, subtypes, supertypes and token-ness only
/// (<see cref="TapFacts"/>).</param>
/// <param name="ForColorless">"For {C}": only a tap that produced colorless mana.</param>
/// <param name="Adds">The printed mana; null for one mana of any type the permanent produced.</param>
/// <param name="Additional">Whether the line prints "additional" (the printed word; it changes nothing).</param>
internal sealed record TappedForManaDef(TapWording Wording, ObjectFilter What, bool ForColorless, string? Adds,
    bool Additional) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.Add(TappedForManaAbility.Watching(context.Card, context.Owner, What, Wording != TapWording.YouTap,
            ForColorless, Adds is null ? null : ManaCost.Parse(Adds)));
}
