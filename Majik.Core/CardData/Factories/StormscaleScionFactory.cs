using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Stormscale Scion (Tarkir: Dragonstorm,
/// {4}{R}{R}). Creature — Dragon 4/4. Oracle text (verified against
/// Scryfall):
///   "Flying
///    Other Dragons you control get +1/+1.
///    Storm (When you cast this spell, copy it for each spell cast before
///    it this turn. Copies become tokens.)"
///
/// The card's base shape (name, type, Dragon subtype, {4}{R}{R}, 4/4) is
/// materialised from the embedded JSON definition
/// (<c>stormscale-scion.json</c>) via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The three printed behaviours
/// (Flying keyword, Dragon-lord anthem, Storm) are layered on top here —
/// the JSON <c>AbilityDefinition</c> schema doesn't yet express keyword
/// markers, lord statics, or Storm, so they live in the factory (same
/// posture as the other JSON-backed cards whose behaviour outgrows the
/// schema).
///
/// ## Implemented (v1)
/// - <b>Flying (CR 702.9)</b> — wired as a <see cref="KeywordAbility"/>
///   marker so <see cref="Majik.Core.Combat.CombatAbilities.HasFlying"/>
///   and <see cref="Majik.Core.Combat.CombatAbilities.CanBlockFlying"/>
///   surface the evasion / block-legality properties. Same shape as
///   <see cref="WallOfSwordsFactory"/>.
/// - <b>Lord static (CR 613.7c / 613.1g)</b>: "Other Dragons you control
///   get +1/+1." Wired via <see cref="Majik.Core.Effects.PtEffects.Lord"/> with
///   <c>matchingSubtype: Dragon, power: 1, toughness: 1, includeSelf:
///   false, allPlayers: false</c> — controller-scoped (opponents' Dragons
///   are unaffected); <c>includeSelf: false</c> honours the printed
///   "Other". Identical shape to <see cref="ElvishArchdruidFactory"/>'s
///   Elf anthem. Registered only when a
///   <see cref="ContinuousEffectsService"/> is supplied.
/// - <b>Storm (CR 702.40a)</b> — <see cref="Majik.Core.Keywords.StormHelper.Build"/>.
///   The Scion is a permanent spell, so each copy becomes a token as it
///   resolves (CR 608.3f), with the spell's copiable values (CR 707.2).
///
/// ## Deferred (v1 gaps)
/// - <b>LTB unregister</b>: the registered <see cref="Majik.Core.Effects.PtEffects.Lord"/>
///   stays on the <see cref="ContinuousEffectsService"/> across zone
///   changes; <see cref="Majik.Core.Effects.PtEffects.Lord"/> short-circuits when
///   the Scion isn't on the battlefield so the bonus lifts correctly (same
///   posture as <see cref="ElvishArchdruidFactory"/>).
/// </summary>
[CardName("Stormscale Scion")]
public static class StormscaleScionFactory
{
    public const string CardName = "Stormscale Scion";
    public const string Slug = "stormscale-scion";
    public const int Power = 4;
    public const int Toughness = 4;

    /// <summary>
    /// Stormscale Scion with Flying and its storm trigger; the Dragon anthem
    /// is not registered (no continuous-effects service). The overload
    /// <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Creature Create(Player owner)
        => Create(owner, continuousEffects: null);

    /// <summary>
    /// Stormscale Scion with its Dragon anthem registered.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="continuousEffects">Layers service to register the
    /// Dragon +1/+1 anthem against. Pass null to skip the anthem.</param>
    public static Creature Create(Player owner, ContinuousEffectsService? continuousEffects)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Creature,
        // Dragon subtype, {4}{R}{R}, 4/4). The JSON carries no abilities —
        // Flying / anthem / Storm are layered on below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        // CR 702.9 — Flying. KeywordAbility marker so CombatAbilities
        // surfaces evasion / block-legality.
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        // ----------------------------------------------------------------
        // Lord static — CR 613.7c (P/T) + CR 613.1g (controller scope).
        //   "Other Dragons you control get +1/+1."
        // allPlayers: false → controller-scoped. includeSelf: false honours
        // the printed "Other".
        // ----------------------------------------------------------------
        if (continuousEffects != null)
        {
            continuousEffects.Register(PtEffects.Lord(
                source: card,
                matchingSubtype: CardSubtype.Dragon,
                power: 1,
                toughness: 1,
                grantedKeywords: null,
                includeSelf: false,
                opponentsOnly: false,
                allPlayers: false));
        }

        // CR 702.40a — storm. A copy of this permanent spell becomes a token as
        // it resolves (CR 608.3f).
        card.AddAbility(StormHelper.Build(card, owner));

        return card;
    }
}
