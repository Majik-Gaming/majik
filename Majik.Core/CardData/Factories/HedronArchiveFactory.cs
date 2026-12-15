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
/// Named-card factory for Hedron Archive (Battle for Zendikar, {4}).
///
/// Artifact. Oracle text:
///   "{T}: Add {C}{C}.
///    {2}, {T}, Sacrifice this artifact: Draw two cards."
///
/// ## Implemented (v1)
/// - Card identity (Artifact, mana cost {4}, owner / controller wiring).
/// - <b>{T}: Add {C}{C}</b> — single <see cref="ManaAbility"/> (CR 605.1).
///   <see cref="ManaCost.Parse"/> folds {C}{C} into the generic bucket per
///   CR 107.4c, yielding two colourless. Same shape as Mind Stone's
///   tap-for-colourless body, doubled.
/// - <b>{2}, {T}, Sacrifice this artifact: Draw two cards</b> — an
///   <see cref="ActivatedAbility"/> bound from <see cref="ArtifactSacrificeDraw"/>: the three
///   costs are paid as it is activated (CR 602.2b applying 601.2h), once, by the activating
///   player, and the sacrifice publishes one <see cref="PermanentSacrificedEvent"/> (CR 701.21a).
///   Resolving only draws two cards for the player who controls the ability (CR 109.5, 121.2):
///   the artifact may have come back as a new object since (CR 400.7) and is not moved again,
///   and a copy of the ability pays nothing (CR 707.10). Empty library is a silent no-op for the
///   unavailable draws (SBAs handle the loss flag via
///   <see cref="Player.MarkTriedToDrawFromEmptyLibrary"/>, CR 704.5b).
/// </summary>
[CardName("Hedron Archive")]
public static class HedronArchiveFactory
{
    public const string CardName = "Hedron Archive";
    public const string PrintedManaCost = "{4}";

    /// <summary>
    /// Effects-aware overload the <b>production</b> <c>GameFacade</c> routed
    /// build dispatches to (the source generator recognises
    /// <c>Create(Player, ContinuousEffectsService)</c> as the effects-aware
    /// overload — see <see cref="FestivalCrasherFactory"/>). The self-sacrifice
    /// is paid as a cost and the game publishes its
    /// <see cref="PermanentSacrificedEvent"/> (CR 701.21a).
    /// </summary>
    public static Artifact Create(Player owner, ContinuousEffectsService? effects) =>
        Create(owner);

    /// <summary>
    /// Canonical builder.
    /// </summary>
    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var archive = new Artifact(CardName, PrintedManaCost);
        archive.SetOwner(owner);
        archive.SetController(owner);

        // ----------------------------------------------------------------
        // {T}: Add {C}{C}.
        // CR 605.1 — mana abilities don't use the stack. {C}{C} folds into
        // the generic bucket via ManaCost.Parse (CR 107.4c) → two colourless.
        // ----------------------------------------------------------------
        archive.AddAbility(new ManaAbility(archive, owner, ManaCost.Parse("CC")));

        // ----------------------------------------------------------------
        // {2}, {T}, Sacrifice this artifact: Draw two cards.
        // CR 602.2b, 601.2h — the three costs are paid as the ability is activated, once; the
        // ability resolves on its own (CR 113.7a) and only draws, for its controller (CR 109.5).
        // ----------------------------------------------------------------
        archive.AddAbility(ArtifactSacrificeDraw.Bind(
            archive, owner, new CostDef.Mana("{2}"), new CostDef.TapSelf(), new CostDef.SacrificeSelf("this artifact"), 2,
            "{2}, {T}, Sacrifice this artifact: Draw two cards."));

        return archive;
    }
}
