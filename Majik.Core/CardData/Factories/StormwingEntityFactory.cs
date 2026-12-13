using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Stormwing Entity (Strixhaven: School of Mages,
/// {3}{U}{U}). Creature — Elemental 3/3. Oracle text (verified against
/// Scryfall):
///   "This spell costs {2}{U} less to cast if you've cast an instant or
///    sorcery spell this turn.
///    Flying
///    Prowess (Whenever you cast a noncreature spell, this creature gets
///    +1/+1 until end of turn.)
///    When this creature enters, scry 2."
///
/// The base shape (name, Creature, Elemental subtype, {3}{U}{U}, 3/3) is
/// materialised from the embedded JSON definition
/// (<c>stormwing-entity.json</c>) via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The printed behaviours
/// (conditional cost reduction, Flying, Prowess, ETB scry 2) are layered on
/// top here — the JSON <c>AbilityDefinition</c> schema doesn't yet express
/// keyword markers, cost reducers, Prowess, or scry, so they live in the
/// factory (same posture as <see cref="StormscaleScionFactory"/> and the
/// other JSON-backed cards whose behaviour outgrows the schema).
///
/// ## Implemented
/// - 3/3 Creature — Elemental at {3}{U}{U}, from the embedded JSON definition.
/// - <b>Cost (CR 601.2f, 118.7)</b>: the shared cost modifier, read from the
///   printed line: {2}{U} less once its caster has cast an instant or sorcery
///   spell this turn.
/// - <b>Flying (CR 702.9)</b>, <b>Prowess (CR 702.108)</b> and <b>enters:
///   scry 2 (CR 603.6a, 701.22)</b>.
///
/// <see cref="Create(CardBuildContext)"/> is what a game builds;
/// <see cref="Create(Player)"/> is the printed shape with no game, so it has
/// no prowess pump to register.
/// </summary>
[CardName("Stormwing Entity")]
public static class StormwingEntityFactory
{
    public const string CardName = "Stormwing Entity";
    public const string Slug = "stormwing-entity";
    public const int Power = 3;
    public const int Toughness = 3;
    private const int ScryAmount = 2;

    private static readonly CostModifierDef Reduction = CostModifierFamily.ReadPrinted(1,
        "This spell costs {2}{U} less to cast if you've cast an instant or sorcery spell this turn.");

    /// <summary>Stormwing Entity as a game builds it.</summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Build(ctx.Owner, ctx.Services.Effects, ctx.Services.Triggers);
    }

    /// <summary>The printed shape, with no game.</summary>
    public static Creature Create(Player owner) => Build(owner, effects: null, triggers: null);

    private static Creature Build(Player owner, ContinuousEffectsService? effects, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Creature,
        // Elemental subtype, {3}{U}{U}, 3/3). The JSON carries no abilities.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        CostModifierFamily.Materialize(card, Reduction);
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        if (effects is not null)
        {
            card.ActiveEffects = effects;
            var prowess = ProwessFactory.Build(card, effects);
            card.AddAbility(prowess);
            triggers?.RegisterTriggeredAbility(prowess);
        }

        card.AddAbility(BuildEtbScry(card, owner, triggers));
        return card;
    }

    /// <summary>
    /// Build the "When this creature enters, scry 2" triggered ability
    /// (CR 603.6a / 701.20). Registered on <paramref name="triggers"/> when
    /// supplied so the runtime queues it on the ETB.
    /// </summary>
    private static TriggeredAbility BuildEtbScry(
        Permanent card,
        Player owner,
        TriggerManager? triggers)
    {
        var condition = Triggers.OnEnterBattlefieldSelf(card);

        var scryEffect = new Effect(
            $"{CardName}: when this creature enters, scry {ScryAmount} (CR 701.22)",
            async ctx =>
            {
                var controller = ctx.You(card);

                await ScryAction.RunAsync(controller, ScryAmount, ctx).ConfigureAwait(false);
            });

        var trigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: condition,
            effects: new IEffect[] { scryEffect },
            activeZones: new[] { ZoneType.Battlefield });

        triggers?.RegisterTriggeredAbility(trigger);
        return trigger;
    }
}
