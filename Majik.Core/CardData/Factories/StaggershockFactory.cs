using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Staggershock (Rise of the Eldrazi, {2}{R}).
///
/// Instant. Oracle text (verified against Scryfall):
///   "Staggershock deals 2 damage to any target.
///    Rebound (If you cast this spell from your hand, exile it as it
///    resolves. At the beginning of your next upkeep, you may cast this
///    card from exile without paying its mana cost.)"
///
/// Staggershock composes two shapes the engine already supports as far as
/// v1 goes:
/// - The <b>burn body</b> is identical to <see cref="ShockFactory"/> /
///   <see cref="PlayWithFireFactory"/> â€” a single 1..1 "any target" request
///   that deals 2 damage via <see cref="Fx.DealDamageAny"/> (CR 115.3 â€”
///   "any target" = creature, player, planeswalker, or battle;
///   CR 120.3 / CR 306.7 â€” planeswalker damage becomes loyalty removal).
/// - Rebound uses the shared stack-exit replacement and upkeep cast (CR 702.88).
///
/// Card shape comes from the embedded JSON (<c>staggershock.json</c>) via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource(string)"/> +
/// <see cref="CardDefinitionFactory"/>. The resolve-time damage body lives
/// in <see cref="BuildSpellDefinition"/> because a
/// <see cref="SpellDefinition"/> needs a target resolver supplied by the
/// caller's <see cref="GameContext"/> (not expressible in the data-only
/// JSON schema).
/// </summary>
[CardName("Staggershock")]
public static class StaggershockFactory
{
    public const string CardName = "Staggershock";
    public const string Slug = "staggershock";
    public const string PrintedManaCost = "{2}{R}";

    /// <summary>CR 119 / CR 120.3 â€” fixed 2 damage to any target.</summary>
    public const int Damage = 2;

    /// <summary>
    /// Build the card shape from the embedded JSON definition and attach the
    /// Rebound keyword marker (CR 702.88 â€” rider deferred, see class xmldoc).
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var def = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Instant)CardDefinitionFactory.Build(def, owner);

        card.AddAbility(new KeywordAbility(Keywords.Rebound.Keyword, card, owner));

        return card;
    }

    /// <summary>
    /// Build the <see cref="SpellDefinition"/> used when Staggershock is cast.
    /// Single 1..1 "any target" request, no X. On resolution deals
    /// <see cref="Damage"/> (2) damage to the chosen target through
    /// <see cref="Fx.DealDamageAny"/> (CR 120.3).
    /// </summary>
    /// <param name="resolver">Target resolver supplied by the caller's
    /// <see cref="GameContext"/> (chosen target â†’ live game object).</param>
    public static SpellDefinition BuildSpellDefinition(Func<object, object> resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: new[]
            {
                TargetRequest.For(TargetSpec.AnyTarget()),
            },
            EffectFactory: chosen =>
            {
                var target = resolver(chosen.Targets[0][0]);
                return new IEffect[]
                {
                    Fx.Inline("Staggershock: 2 damage to any target", () =>
                        Fx.DealDamageAny(target, Damage)),
                };
            });
    }
}
