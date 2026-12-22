using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Abilities;
using Majik.Core.Services;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Rampaging Baloths (Zendikar, {4}{G}{G}).
///
/// Creature — Beast 6/6. Oracle text (verified against Scryfall):
///   "Trample
///    Landfall — Whenever a land you control enters, create a 4/4 green
///    Beast creature token."
///
/// The base shape, with the printed Trample keyword, is the embedded JSON definition
/// <c>rampaging-baloths.json</c>. The landfall ability is the triggered frame its printed line reads to
/// (CR 603.6a, 603.2c, 111.4), so it is installed as a generated card's is.
/// </summary>
[CardName("Rampaging Baloths")]
public static class RampagingBalothsFactory
{
    public const string CardName = "Rampaging Baloths";
    public const string Slug = "rampaging-baloths";
    public const int Power = 6;
    public const int Toughness = 6;

    /// <summary>Name of the 4/4 green Beast token minted on each landfall (CR 111.4).</summary>
    public const string BeastTokenName = "Beast Token";

    /// <summary>Power/toughness of the minted Beast token.</summary>
    public const int TokenPower = 4;
    public const int TokenToughness = 4;

    // "Landfall — Whenever a land you control enters, create a 4/4 green Beast creature token."
    private static readonly TriggeredAbilityDef Landfall = new(TriggerDef.ObjectEnters.Landfall,
        new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), TokenPower, TokenToughness, ManaColor.Green,
            Seq.Of(CardSubtype.Beast), default))
    { Word = "Landfall" };

    /// <summary>
    /// Construct Rampaging Baloths with no live <see cref="TriggerManager"/>: the landfall trigger is attached but not
    /// registered. This is the overload <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Creature Create(Player owner) => Create(owner, zones: null, triggers: null);

    /// <summary>
    /// Construct Rampaging Baloths. When <paramref name="triggers"/> is supplied the landfall trigger is registered; the
    /// token is made through the zones of the resolving game.
    /// </summary>
    public static Creature Create(Player owner, ZoneService? zones, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _ = zones;

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        var landfall = Landfall.Build(card, owner);
        card.AddAbility(landfall);
        triggers?.RegisterTriggeredAbility(landfall);

        return card;
    }
}
