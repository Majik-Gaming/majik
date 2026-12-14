using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Arclight Phoenix (Guilds of Ravnica, {3}{R}).
///
/// Creature — Phoenix 3/2. Oracle text:
///   "Flying, haste
///    At the beginning of combat on your turn, if you've cast three or more
///    instant and sorcery spells this turn, return this card from your
///    graveyard to the battlefield."
///
/// ## Implemented (v1)
/// - 3/2 Phoenix creature with mana cost {3}{R}.
/// - <see cref="KeywordAbility"/> markers for Flying (CR 702.9) and Haste
///   (CR 702.10).
/// - Triggered ability scoped to <see cref="ZoneType.Graveyard"/>
///   (CR 603.6d — abilities that function only from a non-battlefield zone),
///   firing on <see cref="StepStartedEvent"/> for
///   <see cref="Majik.Core.StateMachine.StepStateType.BeginningOfCombat"/>
///   filtered to the controller's own turns, with the printed intervening "if"
///   (CR 603.4): three or more instant and sorcery spells this turn, checked as
///   the ability would trigger and again as it resolves. It returns the Phoenix
///   from its owner's graveyard if it is still there.
/// - The instant and sorcery count is the owner's turn history
///   (<see cref="Player.InstantAndSorcerySpellsCastThisTurn"/>, CR 500.1).
/// </summary>
[CardName("Arclight Phoenix")]
public static class ArclightPhoenixFactory
{
    public const string CardName = "Arclight Phoenix";
    public const string PrintedManaCost = "{3}{R}";

    /// <summary>Instant and sorcery spells the "if" asks for.</summary>
    public const int SpellsRequired = 3;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: 3,
            toughness: 2,
            subtypes: new[] { CardSubtype.Phoenix });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.9 — Flying. CR 702.10 — Haste.
        card.AddAbility(new KeywordAbility("Flying", card, owner));
        card.AddAbility(new KeywordAbility("Haste", card, owner));

        // ----------------------------------------------------------------
        // Begin-combat trigger — CR 603.1 / CR 603.6d / CR 500.4.
        //   "At the beginning of combat on your turn, if you've cast three
        //    or more instant and sorcery spells this turn, return this card
        //    from your graveyard to the battlefield."
        // ----------------------------------------------------------------
        var returnEffect = new Effect(
            $"{CardName}: return from graveyard to battlefield",
            async ctx =>
            {
                // CR 603.6d — the ability functions from the graveyard. The
                // Phoenix may have left it since the ability triggered.
                if (!ctx.SourceIsStillThatCard(abilitySource, ZoneType.Graveyard)) return;
                if (ResolvingGame.Zones(ctx, null) is not { } zones) return;
                // CR 614.12 — what modifies how it enters is asked first.
                await zones.MoveCardAsync(abilitySource, ZoneType.Graveyard, ZoneType.Battlefield, ctx, ctx.You(abilitySource))
                    .ConfigureAwait(false);
            });

        card.AddAbility(new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnStepBegin(
                owner, Majik.Core.StateMachine.StepStateType.BeginningOfCombat),
            effects: new IEffect[] { returnEffect },
            // CR 603.4 — checked as it would trigger and again as it resolves.
            interveningIf: () => abilitySource.Owner!.InstantAndSorcerySpellsCastThisTurn >= SpellsRequired,
            activeZones: new[] { ZoneType.Graveyard }));

        return card;
    }
}
