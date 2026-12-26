using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Monumental Henge (Murders at Karlov Manor
/// Commander / The Big Score — reprinted into Modern-legal sets).
///
/// Land. Oracle text (verified against Scryfall):
///   "This land enters tapped unless you control a Plains.
///    {T}: Add {W}.
///    {2}{W}{W}, {T}: Look at the top five cards of your library. You may
///    reveal a historic card from among them and put it into your hand. Put
///    the rest on the bottom of your library in a random order. (Artifacts,
///    legendaries, and Sagas are historic.)"
///
/// ## Implemented (v1)
/// - <b>Land identity + {T}: Add {W}</b> — the card shape (name, Land type)
///   and the white mana ability are data-driven, loaded from
///   <c>Majik.Core/CardData/Cards/monumental-henge.json</c> via
///   <see cref="CardDefinitionLoader.FromEmbeddedResource"/> and built by
///   <see cref="CardDefinitionFactory"/> (same posture as
///   <see cref="TempleOfMaliceFactory"/>).
/// - <b>ETB tapped unless you control a Plains (CR 614.1c)</b> — registered
///   as a <see cref="ConditionalEntersTappedReplacement"/> on the supplied
///   <see cref="ReplacementBus"/>. Predicate: the land enters untapped iff
///   the controller controls another land (excluding this one) with the
///   Plains subtype. Mirrors the single-subtype branch
///   the check lands use (the engine canonicalises on
///   subtype matching, so any Plains — basic or typed dual — qualifies,
///   matching the printed oracle). The single-arg dispatcher path omits the
///   replacement (shape-only posture shared by every ETB-replacement
///   factory); the full overload wires it when a bus is supplied.
/// - <b>{2}{W}{W}, {T}: look at top 5, may reveal a historic card to hand,
///   rest to the bottom in a random order</b> — an
///   <see cref="ActivatedAbility"/> whose resolution body is supplied in
///   code (the JSON ability schema does not model this multi-step library
///   manipulation). Built via the same selector seam as
///   <see cref="AncientStirringsFactory"/>; the default selector picks the
///   first <em>historic</em> card. Per the reminder text, historic =
///   Artifact (CR 205.2b) OR Legendary supertype (CR 205.4) OR a Saga
///   subtype (CR 715). Remaining cards are shuffled before being re-bottomed
///   so the "random order" clause (CR 701.20a) is honoured.
///
/// ## Deferred (v1 gaps)
/// - <b>Agent-driven "may reveal" prompt</b> — the default selector always
///   reveals if a historic card is present. The selector seam lets tests /
///   future agent wiring model the "may" opt-out (CR 608.2d). Same posture
///   as <see cref="AncientStirringsFactory"/>.
/// - Bottom order is randomised with the game's seeded RNG (<see cref="Majik.Core.Random.GameRandomRegistry"/>),
///   so same-seed games replay.
/// </summary>
[CardName("Monumental Henge")]
public static class MonumentalHengeFactory
{
    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("monumental-henge");

    /// <summary>#3981 — the build a real game uses (<see cref="CardBuildContext"/>):
    /// the land is built against the game's live services, so its triggers,
    /// replacements and effects are wired, not only its shape.</summary>
    public static Land Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var s = ctx.Services;
        return Create(ctx.Owner, replacements: s.Replacements);
    }

    /// <summary>
    /// Construct Monumental Henge owned and controlled by
    /// <paramref name="owner"/>. Single-arg dispatcher path — no
    /// <see cref="ReplacementBus"/> wired, so the ETB-tapped-unless-Plains
    /// replacement is omitted (shape-only posture). The {T}: Add {W} mana
    /// ability and the {2}{W}{W}, {T}: look-at-top-five activated ability are
    /// always attached.
    /// </summary>
    public static Land Create(Player owner) => Create(owner, replacements: null);

    /// <summary>
    /// Construct Monumental Henge with an optional <see cref="ReplacementBus"/>
    /// for full ETB-tapped wiring. When <paramref name="replacements"/> is
    /// supplied, the "enters tapped unless you control a Plains" replacement
    /// is registered (CR 614.1c).
    /// </summary>
    internal static Land Create(Player owner, ReplacementBus? replacements)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var land = (Land)CardDefinitionFactory.Build(Definition, owner);

        // ----------------------------------------------------------------
        // Enters tapped unless you control a Plains (CR 614.1c). Predicate
        // returns true => enters untapped, false => enters tapped. The card
        // itself is excluded via reference equality. Same single-subtype
        // shape as the check lands; HasSubtype(Plains) so any Plains
        // (basic or typed dual) qualifies, matching the printed oracle.
        // ----------------------------------------------------------------
        if (replacements != null)
        {
            replacements.Register(new ConditionalEntersTappedReplacement(
                land,
                entersUntappedIf: (controller, self) =>
                    ControllerControlsPlains(controller, self)));
        }

        // ----------------------------------------------------------------
        // {2}{W}{W}, {T}: Look at the top five cards of your library. You may
        // reveal a historic card from among them and put it into your hand.
        // Put the rest on the bottom of your library in a random order.
        // CR 117 — the "may reveal" choice is made at resolution time; the
        // resolution body is supplied in code (the JSON ability schema does
        // not model this multi-step library manipulation).
        // ----------------------------------------------------------------
        var ability = new ActivatedAbility(
            source: land,
            controller: owner,
            costs: new ICost[]
            {
                new ManaCostCost("{2}{W}{W}"),
                AdditionalCost.Tap(land),
            },
            effects: BuildLookEffect(owner));

        land.AddAbility(ability);

        return land;
    }

    public static IReadOnlyList<IEffect> BuildLookEffect(Player owner) =>
    [
        new Effect(
            "Monumental Henge: look at top 5, may reveal a historic card to hand, " +
            "rest to the bottom of the library in a random order.",
            async ctx =>
            {
                await RevealAndChoose.LookRevealAndTakeAsync(ctx, ctx.Controller ?? owner, 5, IsHistoric,
                    "historic card", "Monumental Henge").ConfigureAwait(false);
            }),
    ];

    public static bool IsHistoric(ICard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return CurrentCharacteristics.HasType(card, CardType.Artifact)
            || CurrentCharacteristics.HasSupertype(card, CardSupertype.Legendary)
            || CurrentCharacteristics.HasSubtype(card, CardSubtype.Saga);
    }

    private static bool ControllerControlsPlains(Player controller, ICard self) =>
        BattlefieldGroupGatherer.ControlledBy(controller)
            .Any(c => !ReferenceEquals(c, self) && CurrentCharacteristics.HasSubtype(c, CardSubtype.Plains));
}
