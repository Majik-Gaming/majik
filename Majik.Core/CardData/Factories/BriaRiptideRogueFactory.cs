using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Creature = Majik.Core.Cards.Creature;
using TriggeredAbilityDef = Majik.Core.Definitions.TriggeredAbilityDef;

namespace Majik.Core.CardData.Factories;

/// <summary>Prowess for the source and its controller's other creatures (CR 702.108, 611.3a)
/// and the printed targeted cast trigger (CR 603.3d, 509.1b).</summary>
[CardName("Bria, Riptide Rogue")]
public static class BriaRiptideRogueFactory
{
    public const string CardName = "Bria, Riptide Rogue";
    public const string PrintedManaCost = "{2}{U}{R}";
    public const int Power = 2;
    public const int Toughness = 2;

    private static readonly Lazy<TriggeredAbilityDef> Cast = TriggeredLineFamily.PrintedFrame(CardName, 3);

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("bria-riptide-rogue");

    /// <summary>Bria as a game builds her.</summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var card = Create(ctx.Owner);
        Permanent source = card;
        var effects = ctx.Services.Effects;
        var triggers = ctx.Services.Triggers;

        // CR 702.108 — Bria's own prowess.
        card.AddAbility(ProwessFactory.Build(card, effects));

        // CR 611.3a, 613.1f — "Other creatures you control have prowess." Each
        // granted instance is registered with the TriggerManager so it fires on
        // its own (CR 702.108b). Membership recomputes live as creatures enter,
        // leave or change controller (CR 611.3a). Same primitive as Sublime
        // Archangel's "other creatures you control have exalted".
        ctx.ContinuousEffectWhileOnBattlefield(card, () => AbilityEffects.PermanentsHave(
            source,
            ObjectFilter.Other & ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl,
            GrantedAbility.Triggered("Prowess", member =>
            {
                var bearer = (Creature)member;
                bearer.ActiveEffects ??= effects;
                return ProwessFactory.Build(bearer, effects);
            }),
            triggers: triggers));
        return card;
    }

    /// <summary>The printed shape and the unblockable cast trigger, with no game
    /// to hold the grant.</summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Stats, Legendary supertype, Otter Rogue subtypes come from the JSON.
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);

        card.AddAbility(Cast.Value.Build(card, owner));
        return card;
    }
}
