using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.Core.Services;
using Majik.Core.Game;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Steel Hellkite (Scars of Mirrodin, {6}).
///
/// Artifact Creature — Dragon 5/5. Oracle text (Scryfall):
///   "Flying.
///    {2}: This creature gets +1/+0 until end of turn.
///    {X}: Destroy each nonland permanent with mana value X whose
///    controller was dealt combat damage by this creature this turn.
///    Activate only once each turn."
///
/// ## Implemented (v1)
/// - 5/5 Artifact Creature — Dragon at {6} (multi-type via
///   <see cref="Card.AddCardType"/>, mirroring Esika's Chariot / Walking
///   Ballista).
/// - <b>Flying</b> (CR 702.9) wired as a <see cref="KeywordAbility"/>
///   marker; combat code reads it directly.
/// - <b>{2}: +1/+0 until end of turn</b>: the shared fixed self pump applies to the same battlefield object
///   as the activation resolves (CR 602.2, 400.7, 613.4c).
/// - <b>{X}: Destroy each nonland permanent with mv = X whose
///   controller was dealt combat damage by this creature this turn.
///   Activate only once each turn.</b>
///   <list type="bullet">
///     <item>Mana cost <c>{X}</c> via <see cref="ManaCostCost"/>; X reads the
///     per-activation ledger (<see cref="ResolutionContext.ChosenX"/>).</item>
///     <item><b>"Dealt combat damage by this creature this turn"</b> is a query
///     on the turn's history of damage (<see cref="TurnState.WasDealtDamageBy(Player, ObjectRef, bool)"/>)
///     about the object the ability is of (<see cref="ResolutionContext.SourceObject"/>,
///     CR 113.7a, 608.2h): a Steel Hellkite that left after activation still sweeps,
///     one that came back is a new object with no damage (CR 400.7), and a bearer of
///     the ability (Agatha's Soul Cauldron) reads its own. Damage to a creature or
///     planeswalker is not damage dealt to its controller (CR 120.3).</item>
///     <item><b>"Activate only once each turn" (CR 602.5b)</b>, and no timing
///     restriction beyond that: the ability is usable whenever its controller
///     has priority, in the combat damage step included. The limit follows this
///     card; a copy of the ability on another permanent (Agatha's Soul
///     Cauldron) is not limited.</item>
///     <item>The sweep destroys every <b>nonland</b> permanent with mana value X
///     that a damaged player controls.</item>
///   </list>
/// </summary>
[CardName("Steel Hellkite")]
public static class SteelHellkiteFactory
{
    public const string CardName = "Steel Hellkite";
    public const string PrintedManaCost = "{6}";
    public const int Power = 5;
    public const int Toughness = 5;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Dragon });

        // CR 301.1 / 302.1 — Artifact Creature: additively flag Artifact
        // so HasType lookups + colour identity see both types.
        card.AddCardType(CardType.Artifact);

        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // CR 702.9 Flying — keyword marker.
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        var pump = new PumpUntilEndOfTurnFamily.Activation("{2}", "This creature", 1, 0, Limited: false);
        card.AddAbility(pump.ToFrame().Bind(card, owner, pump.Render()));

        // ----------------------------------------------------------------
        // {X}: Destroy each nonland permanent with mana value X whose
        // controller was dealt combat damage by this creature this turn.
        // Activate only once each turn (CR 602.5b). Destroy: CR 701.7.
        // ----------------------------------------------------------------
        var sweepEffect = new Effect(
            $"{CardName}: destroy each nonland permanent with mv = X whose controller took combat damage from this creature this turn",
            async ctx =>
            {
                // CR 107.3 — the X chosen for this activation.
                var x = ctx.ChosenX ?? 0;

                await ResolveDestroySweepAsync(x, ctx).ConfigureAwait(false);
            });

        card.AddAbility(new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[] { new ManaCostCost("{X}") },
            effects: new IEffect[] { sweepEffect },
            rebindSafe: true)
        {
            OnceEachTurn = true,
        });

        return card;
    }

    // --- {X}: destroy sweep (CR 701.7b) -----------------------------------
    private static async ValueTask ResolveDestroySweepAsync(int x, ResolutionContext rc)
    {
        // CR 113.7a, 608.2h — "this creature" is the object the ability is of (the
        // bearer when re-homed), also once it has left the battlefield.
        if ((rc.SourceObject ?? rc.Source?.Ref) is not { } source
            || ResolvingGame.Services(rc)?.TurnState is not { } turn
            || rc.Game?.AllPlayers is not { } players) return;

        var damaged = players.Where(p => turn.WasDealtDamageBy(p, source, combat: true)).ToHashSet();
        if (damaged.Count == 0) return;

        // "each NONLAND permanent" — a land's mana value is 0, so without this
        // filter X=0 would sweep lands too.
        var victims = ApnapOrdering.PlayersThisTurn(players)
            .SelectMany(p => p.Zones.Battlefield.GetCards())
            .OfType<Permanent>()
            .Where(c => !CurrentCharacteristics.HasType(c, CardType.Land)
                && c.Controller != null && damaged.Contains(c.Controller)
                && c.GetEffectiveManaValue() == x)
            .ToList();
        // CR 701.7, 702.12b — the destroy funnel: indestructible and regeneration apply.
        await Majik.Core.Primitives.Fx.MoveToGraveyardAsync(victims, ZoneMoveReason.Destroy, rc).ConfigureAwait(false);
    }
}
