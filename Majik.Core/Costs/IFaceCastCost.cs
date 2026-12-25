using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Costs;

/// <summary>
/// A way to cast a card as a spell other than its printed one: the right
/// half of a split card or both halves fused (CR 709.3, 702.102), or an
/// adventurer card's adventure (CR 716.3). The chosen spell travels with the
/// cast: <see cref="SpellCastFlow"/> casts <see cref="Definition"/> in place of
/// the card's own definition, so no second prompt asks which spell it is.
/// </summary>
public interface IFaceCastCost : IAlternativeCost
{
    /// <summary>The name of the spell being cast ("Ice", "Petty Theft").</summary>
    string FaceName { get; }

    /// <summary>The spell's definition for <paramref name="caster"/>, or null
    /// when the engine has none (the cast is then refused).</summary>
    SpellDefinition? Definition(ICard card, Player caster, GameContext ctx);

    /// <summary>CR 709.3a / 709.4d / 716.3b — the characteristics the spell
    /// has on the stack, or null when unknown (it then keeps the card's).</summary>
    SpellFace? Face(ICard card);

    /// <summary>CR 117.1 / 307.1 — whether the spell is a sorcery by itself. It does not decide when it
    /// may be cast: <see cref="Majik.Core.Rules.TimingRules"/> does, for the card read as
    /// <see cref="Face"/>.</summary>
    bool IsSorcerySpeed { get; }

    /// <summary>An effect casts the face without paying its mana cost
    /// (CR 118.9a): the total starts from nothing, not the face's cost.</summary>
    bool WithoutPayingManaCost { get; }

    /// <summary>Whether this way pays the face's mana cost (CR 118.9).</summary>
    bool UsesFaceManaCost => !WithoutPayingManaCost;
}
