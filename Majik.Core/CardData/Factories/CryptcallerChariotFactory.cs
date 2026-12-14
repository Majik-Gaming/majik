using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Cryptcaller Chariot (Duskmourn: House of Horror,
/// {3}{B}).
///
/// Artifact — Vehicle 5/5. Oracle text (Scryfall, verified):
///   "Menace
///    Whenever you discard one or more cards, create that many tapped 2/2
///    black Zombie creature tokens.
///    Crew 2"
///
/// A black graveyard / discard payoff: every discard mints an equal number
/// of tapped Zombie bodies, then those bodies can crew the chariot.
///
/// ## Shape source
/// Card identity (name, {3}{B}, 5/5, Artifact, Vehicle
/// subtype, Menace keyword) is loaded from
/// <c>Majik.Core/CardData/Cards/cryptcaller-chariot.json</c> via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> and built
/// through <see cref="CardDefinitionFactory"/> (same JSON-driven Vehicle
/// shape as Cultivator's Caravan). The discard trigger is attached in code
/// below — the JSON ability schema does not express a discard-linked token
/// trigger.
///
/// ## Implemented (v1)
///
/// - <b>5/5 Artifact — Vehicle at {3}{B} with Menace.</b> An artifact that is
///   not a creature until crewed (CR 301.7); its printed 5/5 applies while it
///   is one. Menace (CR 702.111) is a <see cref="KeywordAbility"/> marker
///   minted by the JSON loader.
///
/// - <b>Discard trigger (CR 603.2c, 701.9a).</b> "Whenever you discard one or
///   more cards, create that many tapped 2/2 black Zombie creature tokens."
///   It watches the discard itself
///   (<see cref="Triggers.YouDiscardOneOrMore"/>): once for the cards
///   discarded together, wherever a replacement or madness sends them; the
///   tokens are one creation, entering tapped (CR 110.5b).
///
/// - <b>Crew 2</b> (CR 702.122): <see cref="CrewCost"/>, paid through the
///   activated ability <see cref="Majik.Core.Keywords.CrewAndSaddle"/> adds
///   from the printed keyword line (<c>KeywordBinder</c>).
///
/// CR rule references: 301.1 / 302.1 (Artifact Vehicle multi-type),
/// 603.2c (trigger), 701.9a (discard), 109.5 ("you"), 111 / 111.6 (tokens,
/// tapped), 702.111 (Menace), 702.122 (Crew).
/// </summary>
[CardName("Cryptcaller Chariot")]
public static class CryptcallerChariotFactory
{
    public const string CardName = "Cryptcaller Chariot";

    /// <summary>Crew cost (CR 702.122) — total tapped power ≥ 2 crews it.</summary>
    public const int CrewCost = 2;

    /// <summary>Vehicle base power.</summary>
    public const int VehiclePower = 5;

    /// <summary>Vehicle base toughness.</summary>
    public const int VehicleToughness = 5;

    /// <summary>The Zombie tokens are 2/2.</summary>
    public const int ZombiePower = 2;
    public const int ZombieToughness = 2;

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("cryptcaller-chariot");

    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = (Artifact)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.YouDiscardOneOrMore(),
            effects: new IEffect[]
            {
                new Effect(
                    $"{CardName}: create that many tapped 2/2 black Zombies (you discarded one or more cards)",
                    static rc => CreateTappedZombiesAsync(rc)),
            },
            activeZones: new[] { ZoneType.Battlefield }));

        return card;
    }

    /// <summary>CR 111.1, 111.4 — "that many" tapped 2/2 black Zombie creature tokens, created at once under
    /// the ability's controller.</summary>
    private static ValueTask CreateTappedZombiesAsync(ResolutionContext rc)
    {
        var spec = new TokenFactory.TokenSpec(
            Name: "Zombie",
            Power: ZombiePower,
            Toughness: ZombieToughness,
            Subtypes: new[] { CardSubtype.Zombie },
            Colors: new[] { ManaColor.Black });

        return TokenFactory.CreateOnBattlefieldAsync(spec, rc.Controller, rc.TriggeringAmount ?? 0, rc, entersTapped: true);
    }
}
