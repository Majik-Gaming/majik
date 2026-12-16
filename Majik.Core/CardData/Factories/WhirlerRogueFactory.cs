using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Whirler Rogue (Kaladesh, {2}{U}{U}).
///
/// Creature — Human Rogue Artificer 2/2. Oracle text (verified against
/// Scryfall):
///   "When this creature enters, create two 1/1 colorless Thopter artifact
///    creature tokens with flying.
///    Tap two untapped artifacts you control: Target creature can't be
///    blocked this turn."
///
/// Modern Affinity / artifact-aggro evasion enabler — a 2/2 body that
/// immediately doubles as two flyers AND turns any creature unblockable by
/// tapping a pair of artifacts (the Thopters it just made qualify). Pairs
/// with the same Thopter token shape printed by
/// <see cref="WhirlerVirtuosoFactory"/>.
///
/// ## Build path
///
/// Identity (2/2 Human Rogue Artificer, {2}{U}{U}) is authored in the
/// embedded JSON definition (<c>Majik.Core/CardData/Cards/whirler-rogue.json</c>)
/// and materialized through <see cref="CardDefinitionFactory"/>. The ETB
/// "create two Thopters" trigger is hand-attached on top; the activation is
/// the frame its printed line reads as.
///
/// ## Implemented (v1)
///
/// - 2/2 <see cref="Creature"/> — Human Rogue Artificer, mana cost
///   {2}{U}{U}. NOTE: Whirler Rogue is a plain blue creature, NOT an
///   artifact — so it cannot pay its own "tap two artifacts" cost (contrast
///   the Thopters it mints, which ARE artifact creatures).
/// - <b>ETB triggered ability</b> (CR 603.6a): "When this creature enters,
///   create two 1/1 colorless Thopter artifact creature tokens with
///   flying." Wired via <see cref="Triggers.OnEnterBattlefieldSelf"/>; on
///   resolution the factory mints TWO 1/1 colourless
///   <see cref="CardSubtype.Thopter"/> creature tokens with Flying (CR
///   702.9) through <see cref="TokenFactory.CreateOnBattlefield"/>, then
///   additively stamps <see cref="CardType.Artifact"/> on each (CR 111.1 —
///   Thopter tokens are artifact creatures; the Token shell is Creature-only,
///   same multi-type stamp as Whirler Virtuoso / Animation Module's Servo).
/// - <b>"Tap two untapped artifacts you control: Target creature can't be
///   blocked this turn."</b>: the frame the line reads as
///   (<see cref="CombatRestrictionThisTurnFamily"/>), bound to the card.
///
/// ## Deferred (v1 gaps)
///
/// - <b>Live TriggerManager / ZoneService wiring</b>: single-arg dispatcher
///   path attaches the ETB trigger structurally (no
///   <see cref="TriggerManager"/> registration), same posture as
///   <see cref="WhirlerVirtuosoFactory.Create(Player)"/>. The minted
///   Thopters enter via the raw zone branch and do NOT publish
///   <see cref="Majik.Core.Events.CardMovedEvent"/> — Soul-Warden-style
///   downstream triggers won't fire (same gap as Animation Module's Servo
///   without zones).
/// </summary>
[CardName("Whirler Rogue")]
public static class WhirlerRogueFactory
{
    public const string CardName = "Whirler Rogue";
    public const int ThopterCount = 2;
    public const int ArtifactsToTap = 2;
    public const int ThopterPower = 1;
    public const int ThopterToughness = 1;
    public const string ThopterTokenName = "Thopter";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("whirler-rogue");

    /// <summary>Construct Whirler Rogue with its two-Thopter trigger and its printed activation.</summary>
    public static Creature Create(Player owner) => Create(owner, effects: null);

    /// <summary>The same card. Neither ability needs <paramref name="effects"/>: each uses the resolving game's.</summary>
    public static Creature Create(Player owner, ContinuousEffectsService? effects)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Identity (2/2 Human Rogue Artificer, {2}{U}{U}) from the embedded
        // JSON definition.
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        Permanent abilitySource = card;

        // ----------------------------------------------------------------
        // ETB triggered ability — CR 603.6a.
        //   "When this creature enters, create two 1/1 colorless Thopter
        //    artifact creature tokens with flying."
        // ----------------------------------------------------------------
        var etbEffect = Effect.WithContext(
            $"{CardName}: create two 1/1 colourless Thopter tokens (flying)",
            ctx =>
            {
                var controller = ctx.You(abilitySource);
                // CR 603.6a, 113.7a — the ability resolves even if this permanent has left (#3998).

                for (var i = 0; i < ThopterCount; i++)
                {
                    var spec = new TokenFactory.TokenSpec(
                        Name: ThopterTokenName,
                        Power: ThopterPower,
                        Toughness: ThopterToughness,
                        Subtypes: new[] { CardSubtype.Thopter },
                        Keywords: new[] { "Flying" },
                        Colors: Array.Empty<ManaColor>());

                    var token = TokenFactory.CreateOnBattlefield(spec, controller);

                    // CR 111.1 — Thopter tokens are artifact creatures. The
                    // TokenFactory shell only stamps Creature; layer Artifact
                    // on additively (mirrors Whirler Virtuoso's Thopter).
                    token.AddCardType(CardType.Artifact);
                }
            });

        var etbTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnEnterBattlefieldSelf(card),
            effects: new IEffect[] { etbEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(etbTrigger);

        // CR 602.2b, 509.1b, 514.2: the printed line's own frame pays the tap and restricts the one target.
        card.AddAbility(CombatRestrictionThisTurnFamily.Printed(card, owner,
            "Tap two untapped artifacts you control: Target creature can't be blocked this turn."));

        return card;
    }
}
