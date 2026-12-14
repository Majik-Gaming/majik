using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Basking Broodscale (Modern Horizons 3,
/// <c>{1}{G}</c>). Creature — Eldrazi Lizard. 2/2.
///
/// Oracle text (Scryfall-verified):
///   "Devoid (This card has no color.)
///    <c>{1}{G}</c>: Adapt 1. (If this creature has no +1/+1 counters on
///    it, put a +1/+1 counter on it.)
///    Whenever one or more +1/+1 counters are put on this creature, you
///    may create a 0/1 colorless Eldrazi Spawn creature token with
///    \"Sacrifice this token: Add {C}.\""
///
/// The card's base shape (name, Creature, Eldrazi + Lizard subtypes,
/// <c>{1}{G}</c>, 2/2) is materialised from the embedded JSON definition
/// (<c>basking-broodscale.json</c>) via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The three printed
/// behaviours (Devoid, the Adapt activated ability, and the
/// counters-placed token trigger) are layered on top here — the JSON
/// <c>AbilityDefinition</c> schema doesn't yet express keyword markers,
/// activated Adapt, or event triggers, so they live in the factory (same
/// posture as <see cref="StormscaleScionFactory"/> and the other
/// JSON-backed cards whose behaviour outgrows the schema).
///
/// ## Implemented (v1)
/// <list type="bullet">
///   <item><b>Devoid (CR 702.114)</b> — stamps <see cref="Card.SetDevoid"/>
///   so <see cref="Majik.Core.Cards.CardColors"/> reports colourless
///   despite the <c>{G}</c> pip, plus a <see cref="KeywordAbility"/>
///   marker (same posture as <see cref="WrithingChrysalisFactory"/> /
///   Sowing Mycospawn).</item>
///
///   <item><b><c>{1}{G}</c>: Adapt 1 (CR 702.116)</b> — delegates to
///   <see cref="AdaptFactory.Build"/> with cost <c>{1}{G}</c>, N=1. The
///   helper handles the CR 702.116b "no +1/+1 counters" gate, stamps the
///   "Adapt 1" keyword marker, and routes the placement through
///   <see cref="CountersService.Add"/> so replacement effects (Hardened
///   Scales / Doubling Season) modify the count AND the post-commit
///   <see cref="CounterAddedEvent"/> publishes — which the token trigger
///   below subscribes to. Identical wiring to
///   <see cref="EmperorOfBonesFactory"/>'s Adapt 2.</item>
///
///   <item><b>Counters-placed trigger (CR 603.6c)</b> — "Whenever one or
///   more +1/+1 counters are put on this creature, you may create a 0/1
///   colorless Eldrazi Spawn creature token …" A
///   <see cref="TriggeredAbility"/> over a self-scoped
///   <see cref="CounterAddedEvent"/> (matches THIS card +
///   <see cref="CounterType.PlusOnePlusOne"/> — same condition shape as
///   Emperor of Bones' ability 3). Fires once per
///   <see cref="CountersService.Add"/> call regardless of how many
///   counters landed (the printed "one or more" floor is implicit — the
///   service only publishes when amount &gt; 0). On resolve the "you may"
///   (CR 117.5) is offered to the controller's
///   <see cref="IPlayerAgent"/> via
///   <see cref="IPlayerAgent.ChooseYesNoAsync"/>; v1 falls back to
///   "auto-create" (yes) when no agent is registered, since the token is
///   a pure-upside option with no cost (Animation Module's auto-pay
///   posture). The token is the shared 0/1 colourless Eldrazi Spawn from
///   <see cref="TokenFactory.CreateEldraziSpawn"/>.</item>
/// </list>
///
/// The Eldrazi Spawn token carries its "Sacrifice this creature: Add {C}."
/// mana ability (sacrifice-cost, no-tap) via the shared
/// <see cref="TokenFactory.CreateEldraziSpawn"/> helper.
/// </summary>
[CardName("Basking Broodscale")]
public static class BaskingBroodscaleFactory
{
    public const string CardName = "Basking Broodscale";
    public const string Slug = "basking-broodscale";
    public const string AdaptCost = "{1}{G}";
    public const int AdaptAmount = 1;

    private const string DevoidKeyword = "Devoid";

    /// <summary>Basking Broodscale as a game builds it. It registers nothing: the
    /// card's zone binds the counters-placed trigger (CR 603.6), and both effects
    /// read the game they resolve in.</summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Create(ctx.Owner);
    }

    /// <summary>The printed card and its abilities, with no game.</summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Creature,
        // Eldrazi + Lizard subtypes, {1}{G}, 2/2). The JSON carries no
        // abilities — Devoid / Adapt / the token trigger are layered below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);
        Permanent abilitySource = card;

        card.SetController(owner);

        // CR 702.114 — Devoid. Stamp IsDevoid so CardColors.GetColors
        // returns empty despite the {G} pip, plus a keyword marker for
        // scans (same posture as Writhing Chrysalis / Sowing Mycospawn).
        card.SetDevoid(true);
        card.AddAbility(new KeywordAbility(DevoidKeyword, card, owner));

        // CR 702.116 — "{1}{G}: Adapt 1." Delegate to AdaptFactory. The
        // helper stamps the "Adapt 1" keyword marker, enforces the
        // "no +1/+1 counters" gate at resolution time (CR 702.116b), and
        // routes the placement through CountersService.Add so the
        // post-commit CounterAddedEvent publishes — which the token
        // trigger below subscribes to.
        var adaptAbility = AdaptFactory.Build(
            card, AdaptCost, AdaptAmount);
        card.AddAbility(adaptAbility);

        // ----------------------------------------------------------------
        // Counters-placed trigger — CR 603.6c.
        //   "Whenever one or more +1/+1 counters are put on this creature,
        //    you may create a 0/1 colorless Eldrazi Spawn creature token
        //    with \"Sacrifice this token: Add {C}.\""
        //
        // Self-scoped CounterAddedEvent (THIS card + +1/+1 counters). Fires
        // once per CountersService.Add call — the printed "one or more"
        // floor is implicit (the service only publishes when amount > 0).
        // Same condition shape as Emperor of Bones' ability 3.
        // ----------------------------------------------------------------
        var tokenEffect = new Effect(
            $"{CardName}: you may create a 0/1 colourless Eldrazi Spawn creature token with \"Sacrifice this token: Add {{C}}.\"",
            async ctx =>
            {
                // CR 603.6c — the source need not still be on the
                // battlefield for this trigger (it's not a leaves-the-
                // battlefield trigger), but the token is created under the
                // controller's control regardless.
                var controller = ctx.You(abilitySource);

                // "You may create …" (CR 117.5) — consult the controller's
                // agent. v1 falls back to "auto-create" (yes) when no agent
                // is registered, since the token is a pure-upside option
                // with no cost (Animation Module's auto-pay posture).
                bool create = !ctx.Decisions.IsSeated(controller)
                    || (await ctx.Decisions.MayAsync(
                        controller, ctx.Game,
                        "Create a 0/1 colorless Eldrazi Spawn creature token?",
                        BotIntent.Token, CardName).ConfigureAwait(false));

                if (!create) return;

                // CR 111.10 — 0/1 colourless Eldrazi Spawn with its
                // "Sacrifice this creature: Add {C}." (sacrifice-cost) mana
                // ability via the shared helper.
                TokenFactory.CreateEldraziSpawn(controller, ResolvingGame.Zones(ctx, null));
            });

        var tokenTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: new EventTriggerCondition<CounterAddedEvent>(
                (e, _) => ReferenceEquals(e.Target, abilitySource)
                          && e.CounterType == CounterType.PlusOnePlusOne),
            effects: new IEffect[] { tokenEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(tokenTrigger);

        return card;
    }
}
