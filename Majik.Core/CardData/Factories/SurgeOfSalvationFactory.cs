using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// CR 702.11, 611.2c. The hexproof grant applies to the controller and their permanents at resolution.
/// CR 615.1. Prevention uses the current recipients' types and controllers and the sources' colors.
/// </summary>
[CardName("Surge of Salvation")]
public static class SurgeOfSalvationFactory
{
    public const string CardName = "Surge of Salvation";
    public const string PrintedManaCost = "{W}";

    private static readonly DamageMatch Prevented = new(
        new(DamageEndpointKind.Filtered, ObjectFilter.Is(ManaColor.Black) | ObjectFilter.Is(ManaColor.Red)),
        new(DamageEndpointKind.Filtered, ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));

    /// <summary>Card shape. Instant {W}.</summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var card = new Instant(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);
        return card;
    }

    /// <summary>
    /// Build the resolve-time <see cref="SpellDefinition"/>. No targets, no
    /// modes. The hexproof grants need <paramref name="continuousEffects"/>
    /// and the damage shield needs <paramref name="replacements"/>; either may
    /// be null in shape-only test paths (the corresponding clause is skipped).
    /// </summary>
    public static SpellDefinition BuildDefinition(
        Player caster,
        ContinuousEffectsService? continuousEffects,
        ReplacementBus? replacements) =>
        new(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: Array.Empty<TargetRequest>(),
            EffectFactory: _ => new IEffect[]
            {
                new Effect(
                    "Surge of Salvation — you + permanents gain hexproof; prevent black/red damage to your creatures",
                    () => Resolve(caster, continuousEffects, replacements)),
            });

    /// <summary>
    /// Apply Surge of Salvation's two clauses. Exposed for tests / bots without
    /// driving the full cast flow.
    /// </summary>
    public static void Resolve(
        Player caster,
        ContinuousEffectsService? continuousEffects,
        ReplacementBus? replacements)
    {
        if (caster == null) return;

        // 1. "You ... gain hexproof until end of turn." (CR 702.11 / CR 514.2)
        //    Player hexproof via the layers service so cleanup tears it down.
        //    "... and permanents you control" → every controlled creature gains
        //    the Hexproof keyword for the turn.
        if (continuousEffects != null)
        {
            using var change = Majik.Core.Primitives.Fx.ChangeTogether(continuousEffects);
            continuousEffects.Register(
                RuleEffects.PlayersHaveHexproofThisTurn(new[] { caster }));

            // CR 611.2c — "permanents you control": every type (#5299).
            foreach (var permanent in caster.Zones.Battlefield.GetCards().OfType<Permanent>().ToList())
            {
                continuousEffects.Register(
                    AbilityEffects.GrantUntilEndOfTurn(permanent, "Hexproof"));
            }
        }

        // 2. "Prevent all damage that black and/or red sources would deal to
        //    creatures you control this turn." (CR 615)
        if (replacements != null)
        {
            replacements.Register(
                new TurnDamageShield(Prevented, new(caster)));
        }
    }
}
