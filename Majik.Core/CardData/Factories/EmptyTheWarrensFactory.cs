using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Empty the Warrens (Time Spiral, {3}{R}).
///
/// Sorcery. Oracle text:
///   "Create two 1/1 red Goblin creature tokens.
///    Storm (When you cast this spell, copy it for each spell cast before
///    it this turn.)"
///
/// ## Implemented (v1)
/// - Sorcery {3}{R} (Red) card shape with owner / controller wired.
/// - <b>Two 1/1 red Goblin tokens</b> — <see cref="BuildResolveEffect"/>
///   creates exactly two 1/1 red Goblin creature tokens (CR 111.4) under
///   the caster via <see cref="TokenFactory.CreateOnBattlefield"/>. When a
///   live <see cref="ZoneService"/> is supplied the tokens publish
///   <see cref="Majik.Core.Events.CardMovedEvent"/> on entry so
///   downstream ETB triggers (Soul Warden, Goblin Chieftain pump-on-entry
///   readouts, lord-side effects) fire on token arrival.
/// - <b>Storm (CR 702.40a)</b> — <see cref="StormHelper.Build"/>: one copy for
///   each other spell cast before it this turn, by any player; the copies'
///   controller may choose new targets for them (CR 707.10c).
/// </summary>
[CardName("Empty the Warrens")]
public static class EmptyTheWarrensFactory
{
    public const string CardName = "Empty the Warrens";
    public const string PrintedManaCost = "{3}{R}";
    public const int GoblinTokenCount = 2;
    public const int GoblinPower = 1;
    public const int GoblinToughness = 1;

    /// <summary>
    /// Empty the Warrens as a Sorcery card with its storm trigger.
    /// </summary>
    public static Sorcery Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Sorcery(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(StormHelper.Build(card, owner));

        return card;
    }

    /// <summary>
    /// <see cref="Create(Player)"/> with the storm trigger registered on
    /// <paramref name="triggers"/>.
    /// </summary>
    public static Sorcery Create(Player owner, TriggerManager triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(triggers);

        var card = new Sorcery(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);

        var storm = StormHelper.Build(card, owner);
        card.AddAbility(storm);
        triggers.RegisterTriggeredAbility(storm);

        return card;
    }

    /// <summary>
    /// Build the "create two 1/1 red Goblin creature tokens" resolve
    /// effect. Threading a live <see cref="ZoneService"/> publishes
    /// <see cref="Majik.Core.Events.CardMovedEvent"/> on token entry so
    /// ETB triggers (Soul Warden / Impact Tremors / lord-pump readouts)
    /// see the arrival.
    /// </summary>
    public static IReadOnlyList<IEffect> BuildResolveEffect(
        Player controller, ZoneService? zoneService = null)
    {
        ArgumentNullException.ThrowIfNull(controller);

        return new IEffect[]
        {
            Effect.WithContext(
                $"{CardName} — create {GoblinTokenCount} 1/1 red Goblin creature tokens",
                rc =>
                {
                    for (var i = 0; i < GoblinTokenCount; i++)
                    {
                        CreateGoblinToken(controller, ResolvingGame.Zones(rc, zoneService));
                    }
                }),
        };
    }

    /// <summary>
    /// Build the no-target Empty the Warrens
    /// <see cref="SpellDefinition"/>. <see cref="SpellCastFlow"/> hands the
    /// <see cref="ChosenSpellParams"/> back to <see cref="EffectFactory"/>;
    /// we ignore the (empty) target slot and delegate to
    /// <see cref="BuildResolveEffect"/>.
    /// </summary>
    public static SpellDefinition BuildDefinition(
        Player controller, ZoneService? zoneService = null)
    {
        ArgumentNullException.ThrowIfNull(controller);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: Array.Empty<TargetRequest>(),
            EffectFactory: _ => BuildResolveEffect(controller, zoneService));
    }

    /// <summary>
    /// Create a single 1/1 red Goblin creature token under
    /// <paramref name="controller"/>. CR 105 / CR 111.4 — red is stamped
    /// via <see cref="TokenFactory.TokenSpec.Colors"/>.
    /// </summary>
    private static Creature CreateGoblinToken(Player controller, ZoneService? zoneService)
    {
        var spec = new TokenFactory.TokenSpec(
            Name: "Goblin",
            Power: GoblinPower,
            Toughness: GoblinToughness,
            Subtypes: new[] { CardSubtype.Goblin },
            // CR 105 / CR 111.4 — "1/1 red Goblin creature token".
            Colors: new[] { ManaColor.Red });

        return TokenFactory.CreateOnBattlefield(spec, controller, zoneService);
    }
}
