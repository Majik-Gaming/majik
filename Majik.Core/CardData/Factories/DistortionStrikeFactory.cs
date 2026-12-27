using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Distortion Strike (Rise of the Eldrazi, {U}).
///
/// Sorcery. Oracle text (verified against Scryfall):
///   "Target creature gets +1/+0 until end of turn and can't be blocked
///    this turn.
///    Rebound (If you cast this spell from your hand, exile it as it
///    resolves. At the beginning of your next upkeep, you may cast this
///    card from exile without paying its mana cost.)"
///
/// Distortion Strike composes three shapes the engine already supports:
/// - The <b>+1/+0 pump</b> mirrors <see cref="DefiantStrikeFactory"/> /
///   <see cref="MonstrousGrowthFactory"/> â€” a single 1..1 "target creature"
///   <see cref="TargetRequest"/> that registers a
///   <see cref="Majik.Core.Effects.PtEffects.PumpUntilEndOfTurn"/>(+1, +0) on the target's
///   <see cref="Creature.ActiveEffects"/> (CR 613.1g layer 7c; CR 514.2 â€”
///   expires in cleanup).
/// - The <b>can't-be-blocked-this-turn rider</b> mirrors
///   <see cref="EarthshakerKhenraFactory"/> /
///   Rogue's Passage â€” a single-target
///   <c>RuleEffects.Cant</c> with
///   <see cref="CombatRestriction.CannotBeBlocked"/> (CR 509.1b)
///   registered on the target's <see cref="Creature.ActiveEffects"/>. The
///   default <c>expiresAtEndOfTurn = true</c> matches the printed "this
///   turn" rider (CR 514.2).
/// - Rebound uses the shared stack-exit replacement and upkeep cast (CR 702.88).
///
/// Card shape comes from the embedded JSON (<c>distortion-strike.json</c>)
/// via <see cref="CardDefinitionLoader.FromEmbeddedResource(string)"/> +
/// <see cref="CardDefinitionFactory"/>. The resolve-time body lives in
/// <see cref="BuildSpellDefinition"/> because a <see cref="SpellDefinition"/>
/// needs a target resolver supplied by the caller's <see cref="GameContext"/>
/// (not expressible in the data-only JSON schema) â€” same posture as
/// <see cref="DefiantStrikeFactory"/>.
///
/// On resolution the pump and the can't-be-blocked grant share a single
/// resolution clause (CR 608.2e); both no-op when the target is no longer a
/// creature on the battlefield (CR 608.2b â€” an illegal target fizzles).
/// </summary>
[CardName("Distortion Strike")]
public static class DistortionStrikeFactory
{
    public const string CardName = "Distortion Strike";
    public const string Slug = "distortion-strike";
    public const string PrintedManaCost = "{U}";

    /// <summary>Layer 7c power bonus (CR 613.1g).</summary>
    public const int PumpPower = 1;

    /// <summary>Layer 7c toughness bonus (CR 613.1g) â€” +0.</summary>
    public const int PumpToughness = 0;

    /// <summary>
    /// Build the card shape from the embedded JSON definition and attach the
    /// Rebound keyword marker (CR 702.88 â€” rider deferred, see class xmldoc).
    /// </summary>
    public static Sorcery Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var def = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Sorcery)CardDefinitionFactory.Build(def, owner);

        card.AddAbility(new KeywordAbility(Keywords.Rebound.Keyword, card, owner));

        return card;
    }

    /// <summary>
    /// Build the <see cref="SpellDefinition"/> used when Distortion Strike is
    /// cast. Single 1..1 "target creature" request, no modes, no X. On
    /// resolution: pump the target +1/+0 until end of turn (CR 514.2) and grant
    /// it can't-be-blocked-this-turn (CR 509.1b).
    /// </summary>
    /// <param name="resolver">Target resolver supplied by the caller's
    /// <see cref="GameContext"/> (chosen target â†’ live game object).</param>
    public static SpellDefinition BuildSpellDefinition(Func<object, object> resolver) =>
        CardText.Families.CombatRestrictionThisTurnFamily.BindFactorySpell(CardName, null, resolver);
}
