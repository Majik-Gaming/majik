using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for This Town Ain't Big Enough (Outlaws of Thunder
/// Junction, {4}{U}).
///
/// Instant. Oracle text (verified against Scryfall):
///   "This spell costs {3} less to cast if it targets a permanent you control.
///    Return up to two target nonland permanents to their owners' hands."
///
/// ## Implemented (v1)
/// - Instant shape {4}{U}, blue — built from the embedded JSON definition
///   (<c>this-town-aint-big-enough.json</c>) via
///   <see cref="CardDefinitionLoader.FromEmbeddedResource(string)"/> +
///   <see cref="CardDefinitionFactory"/>.
/// - <b>Cost reduction (CR 601.2f)</b>: a <see cref="CostModifierDef"/> with a
///   <see cref="CostTargetPrice"/>, as the generated cards have it.
/// - <b>Bounce (CR 701.10)</b>: <see cref="BuildDefinition"/> declares one
///   0..2 "up to two target nonland permanents" <see cref="TargetRequest"/>
///   (MinTargets=0 — "up to" per CR 115.1b — mirrors
///   <see cref="DisperseFactory"/> extended to two targets and
///   <see cref="ElectrolyzeFactory"/>'s single-request multi-target shape).
///   On resolution each chosen target that is still a nonland permanent on the
///   battlefield is returned to its owner's hand; lands and targets that have
///   left the battlefield are no-ops (CR 608.2b — illegal-at-resolution picks
///   are skipped independently).
/// </summary>
[CardName("This Town Ain't Big Enough")]
public static class ThisTownAintBigEnoughFactory
{
    public const string CardName = "This Town Ain't Big Enough";
    public const string Slug = "this-town-aint-big-enough";
    public const string PrintedManaCost = "{4}{U}";

    /// <summary>CR 117.7 — generic reduction when the spell targets a
    /// permanent the caster controls.</summary>
    public const int OwnPermanentTargetGenericReduction = 3;

    /// <summary>CR 115.1b — "Return up to two target nonland permanents."</summary>
    public const int MaxTargets = 2;

    /// <summary>
    /// Build the card shape from the embedded JSON definition and attach the
    /// target-conditional cost-reduction ability (CR 117.7). The resolve-time
    /// SpellDefinition (the bounce) is built on demand via
    /// <see cref="BuildDefinition"/> — mirrors <see cref="MysticalDisputeFactory"/>.
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var def = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Instant)CardDefinitionFactory.Build(def, owner);

        // CR 601.2f: "This spell costs {3} less to cast if it targets a permanent you control." You are the caster.
        card.AddAbility(new CostModifierAbility(new CostModifierDef(ModifierLifetime.ThisSpell, AffectedCaster.Controller,
            CostCondition.Always, CostOperation.Reduce, OwnPermanentTargetGenericReduction)
        {
            Targets = new CostTargetPrice(new TargetSpec(Selector.Permanents(ObjectFilter.YouControl), 1, 1, TargetRules.None)),
        }));

        return card;
    }

    /// <summary>
    /// The live cast path's definition (<see cref="Majik.Core.CardData.NamedSpellDefinitions"/>):
    /// the game's own subsystems and players from the cast context.
    /// </summary>
    public static SpellDefinition Definition(Majik.Core.CardData.SpellTemplates.SpellBindContext ctx) =>
        BuildDefinition(ctx.Zones);

    /// <summary>
    /// Build the "Return up to two target nonland permanents to their owners'
    /// hands" SpellDefinition. Single 0..2 request (CR 115.1b — "up to two"
    /// allows zero). Mirrors <see cref="DisperseFactory.BuildDefinition"/>
    /// extended to two targets.
    /// </summary>
    /// <param name="zoneService">Optional ZoneService for replacement-bus-aware
    /// zone moves. When null, raw zone manipulation is used (shape tests).</param>
    public static SpellDefinition BuildDefinition(ZoneService? zoneService = null) =>
        new(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: new[]
            {
                TargetRequest.For(
                    TargetSpec.Matching(
                        "up to two target nonland permanents",
                        static view => view.Game.AllPlayers
                            .SelectMany(p => p.Zones.Battlefield.GetCards())
                            .OfType<Permanent>()
                            .Where(p => !CurrentCharacteristics.HasType(p, CardType.Land))
                            .Cast<object>()
                            .ToList(),
                        min: 0, max: MaxTargets),
                    BotIntent.Bounce),
            },
            EffectFactory: chosen =>
            {
                var rawTargets = chosen.Targets.Count > 0
                    ? chosen.Targets[0]
                    : Array.Empty<object>();

                return new IEffect[]
                {
                    new Effect(
                        "This Town Ain't Big Enough — return up to two target nonland permanents to their owners' hands",
                        async rc =>
                        {
                            // CR 608.2c — resolve each chosen target
                            // independently; an illegal-at-resolution pick
                            // (left the battlefield, or became a land) is a
                            // no-op without affecting the other target.
                            foreach (var raw in rawTargets)
                            {
                                await ResolveAsync(raw, zoneService, rc).ConfigureAwait(false);
                            }
                        }),
                };
            });

    private static async ValueTask ResolveAsync(object raw, ZoneService? zoneService, ResolutionContext rc)
    {
        // CR 608.2b — target must still be a permanent on the battlefield.
        if (raw is not Permanent target) return;
        if (!target.IsPresentOnBattlefield) return;

        // "Nonland permanent" — a land is not a legal target (CR 608.2b no-op).
        if (CurrentCharacteristics.HasType(target, CardType.Land)) return;

        var targetOwner = target.Owner;
        if (targetOwner == null) return;

        var controller = target.Controller ?? targetOwner;

        // CR 701.10 — return to owner's hand.
        if (zoneService != null)
        {
            await zoneService.MoveCardAsync(target, ZoneType.Battlefield, ZoneType.Hand, rc).ConfigureAwait(false);
        }
        else
        {
            await Majik.Core.Primitives.Fx.BounceToHandAsync(target, rc).ConfigureAwait(false);
        }
    }
}
