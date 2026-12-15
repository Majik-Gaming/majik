using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Cathedral of War (Gatecrash).
///
/// Land. Oracle text (verified against Scryfall):
///   "This land enters tapped.
///    Exalted (Whenever a creature you control attacks alone, that creature
///    gets +1/+1 until end of turn.)
///    {T}: Add {C}."
///
/// <para>
/// Combines two well-trodden shapes:
/// </para>
/// <list type="bullet">
///   <item><b>Enters-tapped {T}:Add{C} land</b> — the colourless mana ability
///     (CR 605.1) and the Land type are declared declaratively in
///     <c>Majik.Core/CardData/Cards/cathedral-of-war.json</c> and materialized
///     via <see cref="CardDefinitionFactory"/>, mirroring the JSON-driven
///     posture of <see cref="BlossomingSandsFactory"/>. The unconditional
///     "This land enters tapped" restriction (CR 614.1c) is registered as an
///     <see cref="EntersTappedReplacement"/> on the supplied
///     <see cref="ReplacementBus"/> (the production load path also matches it
///     off the oracle text via
///     <see cref="Majik.Core.CardData.EntersTappedBinder"/>).</item>
///   <item><b>Exalted (CR 702.83)</b> — the shared trigger from <see cref="Exalted"/>.</item>
/// </list>
///
/// <para>
/// The trigger is added to the card shape with
/// <see cref="Majik.Core.Cards.Card.AddAbility"/>, so the live
/// <see cref="TriggerManager"/> auto-binds it the first time the land crosses
/// a zone boundary onto the battlefield (CR 603.6) — no explicit registration
/// is required on the production single-arg dispatch path.
/// </para>
///
/// </summary>
[CardName("Cathedral of War")]
public static class CathedralOfWarFactory
{
    public const string Slug = "cathedral-of-war";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource(Slug);

    public static Land Create(Player owner) => Create(owner, replacements: null);

    public static Land Create(Player owner, ReplacementBus? replacements)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var land = (Land)CardDefinitionFactory.Build(Definition, owner);

        // CR 614.1c — unconditional "This land enters tapped." Shape-only path
        // (no ReplacementBus) skips registration; same posture as
        // BlossomingSandsFactory. Production also matches this off the printed
        // oracle text via EntersTappedBinder.
        if (replacements != null)
        {
            replacements.Register(new EntersTappedReplacement(land));
        }

        // CR 702.83 — Exalted keyword marker so data-side tools see it.
        land.AddAbility(new KeywordAbility("Exalted", land, owner));

        // CR 702.83a — Exalted, built by the one shared builder (#4218):
        // it triggers only when exactly one creature you control is
        // declared as an attacker, and pumps that creature.
        var exaltedTrigger = Exalted.Build(land, owner);

        // Added to the card shape — the live TriggerManager auto-binds it on
        // the first zone crossing onto the battlefield (no explicit registration
        // needed on the production single-arg dispatch path).
        land.AddAbility(exaltedTrigger);

        return land;
    }
}
