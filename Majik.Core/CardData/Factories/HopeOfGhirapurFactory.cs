using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.Core.Targeting;
using Majik.Core.Game;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Hope of Ghirapur (Aether Revolt, {1}).
///
/// Legendary Artifact Creature — Thopter 1/1. Oracle text:
///   "Flying"
///   "Sacrifice Hope of Ghirapur: Until your next turn, target player
///    who was dealt combat damage by Hope of Ghirapur this turn can't
///    cast noncreature spells."
///
/// <list type="bullet">
///   <item>Flying (CR 702.9) is a <see cref="KeywordAbility"/> marker.</item>
///   <item>The sacrifice is the ability's whole cost (CR 602.2b, 701.16).</item>
///   <item>The target is a player this object has dealt combat damage this turn:
///   a query on the turn's history of damage
///   (<see cref="TurnState.WasDealtDamageBy(Player, ObjectRef, bool)"/>) about
///   <see cref="SelectorView.SourceRef"/>. The cost has moved Hope by the time
///   the ability resolves; the ability still names the object that dealt the
///   damage (CR 113.7a), and a Hope that came back is a new object with none
///   (CR 400.7). The resolution recheck is the same query (CR 608.2b).</item>
///   <item>The restriction lasts until the next turn of the ability's controller
///   begins (CR 109.5, 611.2b), through
///   <see cref="ContinuousEffect.UntilNextTurnOf"/>.</item>
/// </list>
/// </summary>
[CardName("Hope of Ghirapur")]
public static class HopeOfGhirapurFactory
{
    public const string CardName = "Hope of Ghirapur";
    public const string PrintedManaCost = "{1}";
    public const int Power = 1;
    public const int Toughness = 1;

    /// <summary>The printed card with no game to register its restriction in.</summary>
    public static Creature Create(Player owner) => Build(owner, effects: null);

    /// <summary>Hope of Ghirapur as a game builds it.</summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Build(ctx.Owner, ctx.Services.Effects);
    }

    private static Creature Build(Player owner, ContinuousEffectsService? effects)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            supertypes: new[] { CardSupertype.Legendary },
            subtypes: new[] { CardSubtype.Thopter });
        Permanent abilitySource = card;

        // CR 301.1 / 302.1 — Hope of Ghirapur is an Artifact Creature.
        card.AddCardType(CardType.Artifact);

        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.9 — Flying keyword marker. Combat code reads the marker
        // via Majik.Core.Combat.CombatAbilities.HasFlying.
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        ActivatedAbility? sacAbility = null;

        var sacEffect = new Effect(
            $"{CardName}: target damaged player can't cast noncreature spells until your next turn",
            async rc =>
            {
                // CR 701.16 — the cost has sacrificed it. An effect run with the
                // source still there (no cost paid) sacrifices it; a card that
                // has left and come back is a new object (CR 400.7).
                if (rc.SourceIsStillThatPermanent(abilitySource))
                {
                    await Fx.SacrificeAsync(abilitySource, rc).ConfigureAwait(false);
                }

                if (sacAbility == null) return;
                var slots = sacAbility.ChosenTargets;
                if (slots.Count == 0 || slots[0].Count == 0) return;
                // CR 608.2b — the target was rechecked as the ability began to resolve.
                if (slots[0][0] is not Player chosen) return;

                CastingRestrictions.AddNoncreatureSpellRestriction(chosen);
                // CR 109.5, 611.2b — until the next turn of the ability's controller begins.
                ResolvingGame.Effects(rc, effects)?.Register(RuleEffects.WhenItEnds(
                    () => CastingRestrictions.RemoveNoncreatureSpellRestriction(chosen)).UntilNextTurnOf(rc.Controller ?? owner));
            });

        sacAbility = new ActivatedAbility(
            source: card,
            controller: owner,
            // CR 701.16a — pass the in-scope bus so paying the sac cost
            // publishes PermanentSacrificedEvent for aristocrat payoffs.
            costs: new ICost[] { AdditionalCost.Sacrifice(card) },
            effects: new IEffect[] { sacEffect },
            targetRequests: new[]
            {
                TargetRequest.For(
                    TargetSpec.Matching(
                        "target player who was dealt combat damage by Hope of Ghirapur this turn",
                        static view => view.SourceRef is { } source
                            && view.Viewer.Game?.Services.TurnState is { } turn
                            ? view.Game.AllPlayers.Where(p => turn.WasDealtDamageBy(p, source, combat: true))
                                .Cast<object>().ToList()
                            : [])),
            });

        card.AddAbility(sacAbility);

        return card;
    }
}
