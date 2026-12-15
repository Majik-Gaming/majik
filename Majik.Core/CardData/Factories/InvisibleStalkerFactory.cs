using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Invisible Stalker (Innistrad, {1}{U}).
///
/// Creature — Human Rogue 1/1. Oracle text (verified against Scryfall):
///   "Hexproof (This creature can't be the target of spells or abilities
///    your opponents control.)
///    This creature can't be blocked."
///
/// The card's base shape (name, Creature, Human/Rogue subtypes, {1}{U},
/// 1/1) is materialised from the embedded JSON definition
/// (<c>invisible-stalker.json</c>) via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The two printed static
/// riders (Hexproof + "can't be blocked") are layered on top here — the
/// JSON <c>AbilityDefinition</c> schema doesn't express keyword markers or
/// combat restrictions, so they live in the factory (same posture as
/// <see cref="StormscaleScionFactory"/> / <see cref="BladeSplicerFactory"/>
/// and the analogue <see cref="BlightedAgentFactory"/>).
///
/// ## Implemented (v1)
/// - 1/1 <see cref="Creature"/> — Human Rogue at {1}{U}.
/// - <b>Hexproof (CR 702.11)</b> — wired as a <see cref="KeywordAbility"/>
///   marker. This is the live read path:
///   <see cref="Majik.Core.Targeting.TargetLegality"/> consults the
///   "Hexproof" keyword directly to reject targeting by spells / abilities
///   an opponent controls (CR 702.11b). Same shape as the Hexproof rider on
///   <see cref="SigardaHostOfHeronsFactory"/> /
///   <see cref="GeistOfSaintTraftFactory"/>.
/// - <b>Can't be blocked (CR 509.1b)</b> — <see cref="CombatAbilities.Unblockable"/> is read through layer 6.
///
/// ## Deferred (v1 gaps)
/// </summary>
[CardName("Invisible Stalker")]
public static class InvisibleStalkerFactory
{
    public const string CardName = "Invisible Stalker";
    public const string Slug = "invisible-stalker";

    /// <summary>
    /// Construct Invisible Stalker for the named card dispatcher.
    /// </summary>
    public static Creature Create(Player owner) => Create(owner, effects: null);

    /// <summary>
    /// Construct Invisible Stalker with its intrinsic blocking restriction.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="effects">The calling factory’s effects service.</param>
    public static Creature Create(Player owner, ContinuousEffectsService? effects)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Creature,
        // Human/Rogue subtypes, {1}{U}, 1/1). The JSON carries no abilities —
        // Hexproof + Unblockable are layered on below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        // ----------------------------------------------------------------
        // Hexproof — CR 702.11. KeywordAbility marker; this is the LIVE read
        // path — TargetLegality consults the "Hexproof" keyword to reject
        // targeting by an opponent's spells / abilities (CR 702.11b).
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility("Hexproof", card, owner));

        card.AddAbility(new KeywordAbility(CombatAbilities.Unblockable, card, owner));

        return card;
    }
}
