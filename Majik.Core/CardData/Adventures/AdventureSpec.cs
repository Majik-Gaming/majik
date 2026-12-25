using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Adventures;

/// <summary>What the inset of an adventurer-layout card is: it decides what the spell does with its
/// card as it resolves (CR 716.3d, 721.3).</summary>
public enum InsetKind
{
    /// <summary>CR 716 — the card is exiled, and its caster may play it from there.</summary>
    Adventure,

    /// <summary>CR 721 — the card is shuffled into its owner's library.</summary>
    Omen,
}

/// <summary>
/// CR 716, 721 — alternative-characteristics descriptor for the inset (an Adventure or an Omen)
/// of an adventurer-layout card. Attached to the underlying <see cref="Cards.Card"/>
/// via <see cref="Cards.Card.AdventureSpec"/>; consumed by
/// <see cref="Costs.AdventureAlternativeCost"/> and
/// <see cref="Game.SpellCastFlow"/> to drive the cast-as-Adventure path.
///
/// MVP characteristics tracked:
///   - <see cref="Name"/> — Adventure's printed name (CR 716.2 / 716.5).
///   - <see cref="ManaCost"/> — Adventure's printed mana cost
///     (CR 716.3a — only the alternative characteristics are evaluated to
///     see if it can be cast).
///   - <see cref="AdventureType"/> — Instant or Sorcery (CR 716.3b — while
///     on the stack as an Adventure, the spell has only its alternative
///     characteristics, which gates sorcery-speed timing via CR 117.1).
///   - <see cref="BuildDefinition"/> — factory producing a
///     <see cref="SpellDefinition"/> for the Adventure half's effects.
///     The closure receives the caster + a target resolver so it can build
///     the resolution effects without knowing about the engine plumbing.
///
/// A spec made from a definition's inset face (<see cref="Of"/>) also has the <see cref="Face"/>
/// itself, which the cost binds to the card being cast.
/// </summary>
public sealed record AdventureSpec(
    string Name,
    ManaCost ManaCost,
    CardType AdventureType,
    Func<Player, Func<object, object>, SpellDefinition> BuildDefinition)
{
    /// <summary>Is the Adventure half a sorcery (vs an instant)?</summary>
    public bool IsSorcery => AdventureType == CardType.Sorcery;

    /// <summary>Adventure or Omen.</summary>
    public InsetKind Kind { get; init; }

    /// <summary>The definition's inset face, when the card was built from a definition.</summary>
    public FaceDef? Face { get; init; }

    /// <summary>CR 716.3b, 721.3 — the characteristics the card has as this spell.</summary>
    internal SpellFace SpellFace => (Face is { } face
        ? new SpellFace(Name, ManaCost, [AdventureType], face.Printed.Subtypes) { HasFlash = face.HasFlash }
        : SpellFace.Spell(Name, ManaCost, AdventureType)) with { Selection = FaceSelection.Back };

    /// <summary>The spec of a definition's inset face, which has a <see cref="FaceDef.Spell"/>. Two specs
    /// of one face are equal.</summary>
    internal static AdventureSpec Of(FaceDef inset)
    {
        ArgumentNullException.ThrowIfNull(inset);
        var printed = inset.Printed;
        return new AdventureSpec(printed.Name, ManaCost.Parse(printed.ManaCost),
            printed.Types.Contains(CardType.Instant) ? CardType.Instant : CardType.Sorcery,
            inset.InsetSpell)
        {
            Kind = printed.Subtypes.Contains(CardSubtype.Omen) ? InsetKind.Omen : InsetKind.Adventure,
            Face = inset,
        };
    }
}
