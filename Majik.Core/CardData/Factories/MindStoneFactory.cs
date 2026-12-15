using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Mind Stone (Weatherlight, {2}).
///
/// Artifact. Oracle text:
///   "{T}: Add {C}.
///    {1}, {T}, Sacrifice this artifact: Draw a card."
///
/// ## Implemented (v1)
/// - Card identity (Artifact, mana cost {2}, owner / controller wiring).
/// - <b>{T}: Add {C}</b> — single <see cref="ManaAbility"/> (CR 605.1).
///   <see cref="ManaCost.Parse"/> folds {C} into the generic bucket per
///   CR 107.4c (see <c>ManaCost.cs:170</c>). Same shape as Sol Ring /
///   Mana Crypt's tap-for-colourless body.
/// - <b>{1}, {T}, Sacrifice this artifact: Draw a card</b> — an
///   <see cref="ActivatedAbility"/> bound from <see cref="ArtifactSacrificeDraw"/>: the three
///   costs are paid as it is activated (CR 602.2b applying 601.2h), once, by the activating
///   player, and the sacrifice publishes one <see cref="PermanentSacrificedEvent"/> (CR 701.21a).
///   Resolving only draws a card for the player who controls the ability (CR 109.5, 121.2): the
///   stone may have come back as a new object since (CR 400.7) and is not moved again, and a copy
///   of the ability pays nothing (CR 707.10). Empty library is a silent no-op (SBAs handle the
///   loss flag via <see cref="Player.MarkTriedToDrawFromEmptyLibrary"/>).
/// </summary>
[CardName("Mind Stone")]
public static class MindStoneFactory
{
    public const string CardName = "Mind Stone";
    public const string PrintedManaCost = "{2}";

    /// <summary>
    /// Effects-aware overload the <b>production</b> <c>GameFacade</c> routed
    /// build dispatches to (the source generator recognises
    /// <c>Create(Player, ContinuousEffectsService)</c> as the effects-aware
    /// overload — Festival-Crasher pattern). The self-sacrifice is paid as a
    /// cost and the game publishes its <see cref="PermanentSacrificedEvent"/>
    /// (CR 701.21a), so the overload takes nothing from <paramref name="effects"/>.
    /// </summary>
    public static Artifact Create(Player owner, ContinuousEffectsService? effects) =>
        Create(owner);

    /// <summary>
    /// Canonical builder.
    /// </summary>
    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var stone = new Artifact(CardName, PrintedManaCost);
        stone.SetOwner(owner);
        stone.SetController(owner);

        // ----------------------------------------------------------------
        // {T}: Add {C}.
        // CR 605.1 — mana abilities don't use the stack. {C} folds into
        // the generic bucket via ManaCost.Parse (see ManaCost.cs:170).
        // ----------------------------------------------------------------
        stone.AddAbility(new ManaAbility(stone, owner, ManaCost.Parse("C")));

        // ----------------------------------------------------------------
        // {1}, {T}, Sacrifice this artifact: Draw a card.
        // CR 602.2b, 601.2h — the costs are paid as the ability is activated, once; the ability
        // resolves on its own (CR 113.7a) and only draws, for its controller (CR 109.5).
        // ----------------------------------------------------------------
        stone.AddAbility(ArtifactSacrificeDraw.Bind(
            stone, owner, new CostDef.Mana("{1}"), new CostDef.TapSelf(), new CostDef.SacrificeSelf("this artifact"), 1,
            "{1}, {T}, Sacrifice this artifact: Draw a card."));

        return stone;
    }
}
