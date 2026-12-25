using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Emrakul, the Promised End (Eldritch Moon, {13}).
///
/// Legendary Creature — Eldrazi 13/13. Oracle text (Scryfall, verified):
///   "This spell costs {1} less to cast for each card type among cards in
///    your graveyard.
///    When you cast this spell, you gain control of target opponent during
///    that player's next turn. After that turn, that player takes an extra
///    turn.
///    Flying, trample, protection from instants"
///
/// The card's base shape (name, Legendary supertype, Eldrazi subtype, {13},
/// 13/13) is materialised from the embedded JSON definition
/// (<c>emrakul-the-promised-end.json</c>) via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The printed behaviours are
/// layered on here — the JSON <c>AbilityDefinition</c> schema doesn't
/// express cost reduction or cast triggers, so they live in the
/// factory (same posture as <see cref="KozilekButcherOfTruthFactory"/> /
/// <see cref="EmrakulTheAeonsTornFactory"/>).
///
/// ## Implemented (v1)
/// - <b>13/13 Legendary Creature — Eldrazi at {13}</b> (mana value 13,
///   colourless — CR 105.2c, no coloured symbols).
/// - <b>Graveyard reduction (CR 205.2b, 601.2f)</b>: {1} less for each distinct card type in your graveyard.
/// - <b>Flying (CR 702.9)</b>: <see cref="KeywordAbility"/>("Flying") marker
///   — combat code reads via
///   <see cref="Majik.Core.Combat.CombatAbilities"/> (same wiring shape as
///   every other named factory).
/// - <b>Trample (CR 702.19)</b>: <see cref="KeywordAbility"/>("Trample")
///   marker.
/// - <b>Protection from instants (CR 702.16)</b>: bound from the card data by
///   <see cref="Majik.Core.CardData.KeywordBinder"/> (#3892) and read by
///   <see cref="Majik.Core.Rules.Protection.IsProtectedFrom"/>. This factory
///   adds nothing.
///
/// - <b>Cast trigger — "When you cast this spell, you gain control of target
///   opponent during that player's next turn. After that turn, that player
///   takes an extra turn." (CR 603.1 / CR 724.1 / CR 500.7)</b>: attached as
///   a <see cref="TriggeredAbility"/> on Emrakul's own
///   <see cref="SpellCastEvent"/> while it is on the stack
///   (<c>activeZones = {Stack}</c>, same shape as Bloodbraid Elf's cascade —
///   the <see cref="TriggerManager"/> auto-binds the card on its Hand → Stack
///   move and registers the trigger). A 1..1 "target opponent" request
///   gathers the controller's opponents live; on resolution the chosen
///   opponent's next turn is taken over via the
///   <see cref="ControlPlayerRegistry"/> (shipped #1688, wired through
///   <see cref="ControlPlayerRegistryProvider"/> exactly as
///   <see cref="MindslaverFactory"/>), carrying the extra-turn-after rider so
///   the controlled opponent takes an extra turn once the controlled turn
///   ends.
///
/// ## Deferred sub-caveats (CR 724.5 / 724.6 — documented, not modelled)
/// - The controller still can't make the controlled opponent concede
///   (CR 724.6); engine-resolved random choices (discard at random) are
///   unaffected. Neither regresses existing behaviour — see
///   <see cref="ControlPlayerRegistry"/>'s class doc.
/// </summary>
[CardName("Emrakul, the Promised End")]
public static class EmrakulThePromisedEndFactory
{
    private static readonly CostModifierDef Reduction = CostModifierFamily.ReadPrinted(1,
        "This spell costs {1} less to cast for each card type among cards in your graveyard.");

    public const string CardName = "Emrakul, the Promised End";
    public const string Slug = "emrakul-the-promised-end";
    public const int Power = 13;
    public const int Toughness = 13;

    /// <summary>
    /// Construct Emrakul, the Promised End owned and controlled by
    /// <paramref name="owner"/>. The graveyard-card-type cost reducer, the
    /// Flying + Trample keyword markers are attached. The on-cast take-control trigger is deferred
    /// (see class xmldoc — no CR 724 ControlPlayer primitive exists yet).
    /// </summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Legendary
        // Creature, Eldrazi subtype, {13}, 13/13). The JSON carries no
        // abilities — the cost reducer / keywords are layered
        // on below (same posture as KozilekButcherOfTruthFactory).
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        CostModifierFamily.Materialize(card, Reduction);

        // CR 702.9 — Flying marker. Combat-side reads via CombatAbilities;
        // the marker keeps the keyword-scan surface uniform.
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        // CR 702.19 — Trample marker.
        card.AddAbility(new KeywordAbility("Trample", card, owner));

        // CR 702.16 — Protection from instants. The predicate closes over
        // the live spell's types so the same spell instance flowing through
        // targeting / damage / blocking gates is evaluated against its
        // current type line (CR 105/305 — types can be mutated by
        // continuous effects; we read off the card at gate time). The
        // quality string "instants" is the discoverability marker. Same
        // SpellPredicate surface as Emrakul, the Aeons Torn.

        // ----------------------------------------------------------------
        // Cast trigger (CR 603.1 / CR 724.1 / CR 500.7):
        //   "When you cast this spell, you gain control of target opponent
        //    during that player's next turn. After that turn, that player
        //    takes an extra turn."
        // Fires on Emrakul's own SpellCastEvent while it's on the stack
        // (activeZones = {Stack}, same shape as Bloodbraid Elf's cascade —
        // the TriggerManager auto-binds the card's triggers when it crosses
        // Hand → Stack, and registers this one because its active zone is the
        // Stack). The 1..1 target-opponent request gathers opponents live
        // from the controller's GameContext; on resolution the chosen
        // opponent's next turn is taken over via the live
        // ControlPlayerRegistry, with Emrakul's extra-turn rider
        // (CR 500.7) so that opponent takes an extra turn afterwards.
        // ----------------------------------------------------------------
        var castTrigger = BuildCastTrigger(card, owner);
        card.AddAbility(castTrigger);

        return card;
    }

    /// <summary>
    /// CR 603.1 / CR 724.1 / CR 500.7 — Emrakul's on-cast take-control
    /// trigger. Fires on Emrakul's own <see cref="SpellCastEvent"/> while it
    /// is on the stack. The 1..1 target request gathers the controller's
    /// opponents live; on resolution the chosen opponent's next turn is taken
    /// over via the live <see cref="ControlPlayerRegistry"/> (resolved through
    /// <see cref="ControlPlayerRegistryProvider"/>, the same indirection
    /// Mindslaver uses), carrying the extra-turn-after rider so the controlled
    /// opponent takes an extra turn once the controlled turn ends.
    /// </summary>
    private static TriggeredAbility BuildCastTrigger(Permanent card, Player owner)
    {
        // CR 603.6a — "when you cast this spell": fires only for Emrakul's
        // own SpellCastEvent (reference identity against the card).
        var condition = new EventTriggerCondition<SpellCastEvent>(
            (e, _) => ReferenceEquals(e.Spell.Card, card));

        TriggeredAbility? trigger = null;
        var effect = new Effect(
            $"{CardName}: control target opponent's next turn + extra turn after (CR 724.1, 500.7)",
            () =>
            {
                if (trigger == null) return;
                if (trigger.ChosenTargets.Count == 0) return;
                if (trigger.ChosenTargets[0].Count == 0) return;
                // CR 608.2b — illegal / no target → no-op.
                if (trigger.ChosenTargets[0][0] is not Player targetOpponent) return;

                // CR 724.1 + CR 500.7 — gain control of the target opponent's
                // next turn, with Emrakul's "after that turn, that player
                // takes an extra turn" rider. Registry resolved at resolution
                // time via the provider (keyed by the controlling player).
                // Null in shape-only construction → no-op (the trigger is
                // still attached for shape inspection).
                var registry = ControlPlayerRegistryProvider.Get(owner);
                registry?.GrantControl(
                    controller: owner,
                    controlled: targetOpponent,
                    extraTurnAfter: true);
            });

        trigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: condition,
            effects: new IEffect[] { effect },
            targetRequests: new[]
            {
                TargetRequest.For(TargetSpec.Opponent(), bringsItsPool: true),
            },
            // CR 702.85-style on-cast trigger — active while the spell is on
            // the stack (mirrors Bloodbraid Elf's cascade). The TriggerManager
            // auto-binds the card on its Hand → Stack move and registers this
            // trigger because its active zone is the Stack.
            activeZones: new[] { ZoneType.Stack });

        return trigger;
    }
}
