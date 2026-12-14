using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for It That Betrays (Rise of the Eldrazi, {12}).
///
/// Creature — Eldrazi 11/11. Oracle text (Scryfall, verified):
///   "Annihilator 2 (Whenever this creature attacks, defending player
///    sacrifices two permanents of their choice.)
///    Whenever an opponent sacrifices a nontoken permanent, put that card
///    onto the battlefield under your control."
///
/// ## Implemented (v1)
/// - 11/11 Creature — Eldrazi at {12}; owner / controller wired.
/// - <b>Annihilator 2 (CR 702.86)</b>: shipped via
///   <see cref="AnnihilatorFactory.Build"/> — the per-attacker trigger
///   fires on <see cref="Majik.Core.Domain.DomainEvents.CreatureAttacksEvent"/>
///   and routes the two sacrifice picks through
///   <see cref="IPlayerAgent.ChooseFromBattlefieldAsync"/> when an agent
///   selector is supplied; deterministic first-two-permanents fallback
///   otherwise. Each sacrifice
///   publishes a <see cref="PermanentSacrificedEvent"/> — the very surface
///   the steal trigger below feeds on (defending player = sacrificing
///   player, CR 701.16a). A discoverability
///   <see cref="KeywordAbility"/>("Annihilator", arg: 2) marker is stamped
///   alongside.
/// - <b>Sacrifice-steal trigger (CR 603.1 + CR 701.16)</b>: "Whenever an
///   opponent sacrifices a nontoken permanent, put that card onto the
///   battlefield under your control." A <see cref="TriggeredAbility"/> over
///   the dedicated <see cref="PermanentSacrificedEvent"/>, filtered to
///   (<see cref="PermanentSacrificedEvent.SacrificingPlayer"/> is an
///   opponent of the controller AND
///   <see cref="PermanentSacrificedEvent.WasToken"/> is false). On
///   resolution the sacrificed card — already in its owner's graveyard
///   (CR 701.16a) — is pulled onto the controller's battlefield under their
///   control via <see cref="Fx.ReturnFromGraveyardToBattlefield"/> (CR
///   701.20). Steals nontoken permanents only: a token in the graveyard
///   ceases to exist as an SBA (CR 111.7) so there is nothing to put onto
///   the battlefield.
///
/// ## Deferred (v1 gaps)
/// - <b>Target prompting on the steal</b>: the steal has no chosen target —
///   it operates on the card carried by the triggering event ("that card"),
///   captured off the live <see cref="PermanentSacrificedEvent"/> at trigger
///   time. No agent prompt is needed.
/// - <b>Annihilator "attacks each combat if able"</b>: It That Betrays has
///   no must-attack restriction (only Ulamog's Crusher prints it), so
///   nothing is deferred there.
/// </summary>
[CardName("It That Betrays")]
public static class ItThatBetraysFactory
{
    public const string CardName = "It That Betrays";
    public const string PrintedManaCost = "{12}";
    public const int Power = 11;
    public const int Toughness = 11;
    public const int AnnihilatorValue = 2;

    /// <summary>It That Betrays as a game builds it. It registers nothing: the
    /// card's zone binds both triggers (CR 603.6), and their effects read the game
    /// they resolve in.</summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Create(ctx.Owner);
    }

    /// <summary>The printed card and its abilities, with no game.</summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Eldrazi });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // CR 702.86 — Annihilator 2. Marker for discoverability + the wired
        // trigger (AnnihilatorFactory.Build). Its sacrifices publish
        // PermanentSacrificedEvent in the game it resolves in — the surface the
        // steal trigger below consumes (CR 701.21a: the defending player is the
        // sacrificing player).
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility(
            "Annihilator", card, owner, arg: AnnihilatorValue));

        card.AddAbility(AnnihilatorFactory.Build(source: card, n: AnnihilatorValue));

        // ----------------------------------------------------------------
        // Sacrifice-steal trigger — CR 603.1 + CR 701.16.
        //   "Whenever an opponent sacrifices a nontoken permanent, put that
        //    card onto the battlefield under your control."
        // Fires on the dedicated PermanentSacrificedEvent, scoped to an
        // OPPONENT of the controller (CR 109.5) and a NONTOKEN permanent
        // (CR 111.7 — a token in the graveyard ceases to exist). "That card"
        // is captured off the live event at match time.
        // ----------------------------------------------------------------
        var stealCondition = Triggers.OnSacrifice((e, ability) =>
        {
            // "an opponent" — any player that is not the controller (CR
            // 102.1). Re-read the live controller so a control change is
            // honoured.
            var controller = abilitySource.Controller ?? owner;
            if (ReferenceEquals(e.SacrificingPlayer, controller)) return false;
            // "a nontoken permanent" — tokens cease to exist in the
            // graveyard (CR 111.7), nothing to steal.
            if (e.WasToken) return false;
            // CR 603.2c — each firing names its own sacrificed permanent.
            if (e.SacrificedCard is Card named) (ability as TriggeredAbility)?.SetTriggeringObject(named);
            return true;
        });

        var stealEffect = new Effect(
            $"{CardName}: put the sacrificed nontoken permanent onto the battlefield under your control",
            async rc =>
            {
                if (rc.TriggeringObject?.Card is not { } sacrificed) return;
                var controller = rc.You(abilitySource);
                // CR 701.20 — the sacrificed card is in its owner's
                // graveyard (CR 701.16a); pull it onto the controller's
                // battlefield under their control. Guard: only steal a card
                // still resident in a graveyard (CR 608.2 — if it has since
                // moved, the steal does nothing).
                if (!rc.TriggeringCardIsStillThatCard(sacrificed, ZoneType.Graveyard)) return;
                // #4710 — the awaited move: a choice made as it enters (CR 614.1c "you
                // may pay life / reveal a card, or it enters tapped", CR 614.12 "as this
                // enters, choose") is asked.
                await Fx.ReturnFromGraveyardToBattlefieldAsync(sacrificed, controller, rc, ResolvingGame.Zones(rc, null))
                    .ConfigureAwait(false);
            });

        var stealTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: stealCondition,
            effects: new IEffect[] { stealEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(stealTrigger);

        return card;
    }
}
