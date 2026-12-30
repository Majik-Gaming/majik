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

/// <summary>What a tapped-for-mana trigger adds, beside printed symbols and the produced type.</summary>
internal enum TappedMana
{
    /// <summary>The printed symbols, or one mana of any type the permanent produced.</summary>
    Printed,

    /// <summary>One mana of the color chosen as the source entered (CR 607.2d).</summary>
    ChosenColor,

    /// <summary>Two mana, each of any color (CR 106.1b).</summary>
    TwoInAnyCombination,
}

/// <summary>CR 605.1b, 605.4a, 106.12a: a triggered mana ability that triggers on a permanent being tapped for mana
/// and resolves at once.</summary>
/// <param name="What">The tapped permanent: card types, subtypes, supertypes and token-ness only
/// (<see cref="TapFacts"/>).</param>
/// <param name="ForColorless">"For {C}": only a tap that produced colorless mana.</param>
/// <param name="Adds">The printed mana; null for one mana of any type the permanent produced.</param>
/// <param name="Additional">Whether the line prints "additional" (the printed word; it changes nothing).</param>
/// <param name="Attached">"Enchanted [land]": only the permanent the source is attached to (CR 303.4).</param>
/// <param name="Mana">A choice of color in place of <paramref name="Adds"/>.</param>
/// <param name="Damage">"And [the source] deals N damage to the player": part of the same mana ability (CR 605.4a).</param>
internal sealed record TappedForManaDef(TapWording Wording, ObjectFilter What, bool ForColorless, string? Adds,
    bool Additional, bool Attached = false, TappedMana Mana = TappedMana.Printed, int Damage = 0) : FrameDef
{
    internal override IEnumerable<LinkDef> Reads =>
        Mana == TappedMana.ChosenColor ? [new LinkDef.Chosen(ChoiceSlot.Color)] : [];

    internal override void Materialize(FrameBuildContext context)
    {
        if (!Attached)
        {
            context.Add(TappedForManaAbility.Watching(context.Card, context.Owner, What, Wording != TapWording.YouTap,
                ForColorless, Adds is null ? null : ManaCost.Parse(Adds), Damage));
            return;
        }

        var card = (Cards.Card)context.Card;
        context.Add(Mana switch
        {
            TappedMana.ChosenColor => TappedForManaAbility.ForAttachedLandLinkedColor(card, context.Owner),
            TappedMana.TwoInAnyCombination => TappedForManaAbility.ForAttachedLand(card, context.Owner, TriggeredManaAbility.TwoOfAnyColors),
            _ => TappedForManaAbility.ForAttachedLand(card, context.Owner, [ManaCost.Parse(Adds!)]),
        });
    }
}

/// <summary>"Whenever a land's ability causes you to add one or more mana of the chosen color, add an additional one mana
/// of that color." (CR 605.1b, 605.4a, 607.2d): a mana ability that triggers on mana being added, not on a tap.</summary>
internal sealed record ManaAddedDef : FrameDef
{
    internal override IEnumerable<LinkDef> Reads => [new LinkDef.Chosen(ChoiceSlot.Color)];

    internal override void Materialize(FrameBuildContext context) =>
        context.Add(new ManaAddedAbility((Cards.Card)context.Card, context.Owner));
}
