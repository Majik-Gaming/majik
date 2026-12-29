using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>The Goose Mother's Food creation on entry (CR 107.16, 603.6a) and its printed attack trigger (CR 508.1f).</summary>
[CardName("The Goose Mother")]
public static class TheGooseMotherFactory
{
    public const string CardName = "The Goose Mother";
    public const string Slug = "the-goose-mother";

    private const string FlyingKeyword = "Flying";
    private static readonly Lazy<TriggeredAbilityDef> Attack = TriggeredLineFamily.PrintedFrame(CardName, 4);

    /// <summary>
    /// Construct The Goose Mother with no live wiring. Both triggers are
    /// attached for shape observability but not registered with any
    /// <see cref="TriggerManager"/>; counter placements / Food ETBs bypass the
    /// replacement / event / zone buses. Suitable for shape / dispatcher
    /// tests. This is the overload <see cref="NamedCardFactory"/> dispatches
    /// to.
    /// </summary>
    public static Creature Create(Player owner) =>
        Create(owner, zones: null, triggers: null, replacements: null);

    /// <summary>
    /// Construct The Goose Mother with optional runtime services.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="zones">When supplied, every Food token's ETB routes
    /// through <see cref="ZoneService.MoveCardTo"/> so
    /// <see cref="CardMovedEvent"/> publishes.</param>
    /// <param name="triggers">When supplied, both triggers register so
    /// the matching event lands the ability on the stack automatically
    /// (CR 603.2).</param>
    /// <param name="replacements">Routed through
    /// <see cref="CountersService.Add"/> for the ETB counters (Hardened Scales
    /// / Doubling Season bumps — CR 614).</param>
    public static Creature Create(
        Player owner,
        ZoneService? zones,
        TriggerManager? triggers,
        ReplacementBus? replacements)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Legendary,
        // Creature, Bird + Hydra subtypes, {X}{G}{U}, 2/2). The JSON carries
        // no abilities — Flying + both triggers are layered on below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner, replacements);
        Permanent abilitySource = card;

        card.SetController(owner);

        // The generic EntersWithCountersBinder adds the cast X as the Goose enters (CR 614.1d).
        card.AddAbility(new KeywordAbility(FlyingKeyword, card, owner));

        // Its Food trigger independently uses the entering spell's X, rounded up (CR 107.16, 400.7d).
        var foodEffect = Effect.WithContext(
            $"{CardName}: create half X Food tokens, rounded up (CR 111.10)",
            rc =>
            {
                // CR 400.7d / 608.2h — the X of the spell this Goose was.
                var x = rc.ChosenX ?? 0;
                var foodCount = (x + 1) / 2; // ceil(X / 2)
                var controller = rc.You(abilitySource);
                for (var i = 0; i < foodCount; i++)
                {
                    TokenFactory.CreateFood(controller, ResolvingGame.Zones(rc, zones));
                }

            });

        var foodTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnEnterBattlefieldSelf(card),
            effects: new IEffect[] { foodEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(foodTrigger);
        triggers?.RegisterTriggeredAbility(foodTrigger);

        var attackTrigger = Attack.Value.Build(card, owner);
        card.AddAbility(attackTrigger);
        triggers?.RegisterTriggeredAbility(attackTrigger);

        return card;
    }
}
