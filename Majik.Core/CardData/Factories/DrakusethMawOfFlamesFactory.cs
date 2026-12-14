using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Drakuseth, Maw of Flames (Core Set 2020,
/// {4}{R}{R}{R}). Legendary Creature — Dragon 7/7. Oracle text (verified
/// against Scryfall):
///   "Flying
///    Whenever Drakuseth attacks, it deals 4 damage to any target and 3
///    damage to each of up to two other targets."
///
/// ## Shape source
/// Card identity (name, {4}{R}{R}{R}, 7/7, Legendary Creature — Dragon) is
/// loaded from <c>Majik.Core/CardData/Cards/drakuseth-maw-of-flames.json</c>
/// via <see cref="CardDefinitionLoader.FromEmbeddedResource"/> and built
/// through <see cref="CardDefinitionFactory"/>. The Flying keyword marker and
/// the attack burn trigger are attached in code below — the JSON
/// <c>AbilityDefinition</c> schema doesn't yet express attack triggers or
/// multi-"any target" damage (same posture as
/// <see cref="BloodhallPriestFactory"/> / <see cref="GlorybringerFactory"/>).
///
/// ## Implemented (v1)
/// - <b>7/7 Legendary Creature — Dragon at {4}{R}{R}{R}</b>, owner/controller
///   wired.
/// - <b>Flying (CR 702.9)</b> — keyword marker via <see cref="KeywordAbility"/>,
///   read by the combat/block subsystem the same way every printed Flyer is.
/// - <b>Attack burn trigger (CR 508.1f / 603.1)</b>: a single
///   <see cref="TriggeredAbility"/> on <see cref="Triggers.OnAttackSelf"/>
///   carrying two <see cref="TargetRequest"/>s —
///   <list type="number">
///     <item><description>a 1..1 "any target" that takes
///       <see cref="MajorDamage"/> (4); and</description></item>
///     <item><description>a 0..2 "up to two other targets" request, each
///       taking <see cref="MinorDamage"/> (3) (CR 115.1b).</description></item>
///   </list>
///   The damage is dealt at once, through <see cref="Fx.DealDamageAny"/>.
///   Targets illegal on resolution are dealt none (CR 608.2b).
///
/// ## "each of up to two OTHER targets" (CR 115.3, 601.2c)
/// "Other" means other than the first target (Drakuseth itself stays legal).
/// Both are targets of one instance of "target", so they differ from each
/// other; the request is also distinct from the first
/// (<see cref="TargetRequest.DistinctFromRequest"/>).
///
/// ## Wiring overloads
/// - <see cref="Create(Player)"/> — shape + trigger attached for observability;
///   nothing registered on a trigger manager. This is the overload
///   <see cref="NamedCardFactory"/> dispatches to.
/// - <see cref="Create(Player, TriggerManager?)"/> — trigger registered so the
///   bus drives it automatically on <c>CreatureAttacksEvent</c>.
///
/// </summary>
[CardName("Drakuseth, Maw of Flames")]
public static class DrakusethMawOfFlamesFactory
{
    public const string CardName = "Drakuseth, Maw of Flames";
    public const string Slug = "drakuseth-maw-of-flames";

    /// <summary>CR 119.3 — damage dealt to the first ("any target") clause.</summary>
    public const int MajorDamage = 4;

    /// <summary>CR 119.3 — damage dealt to each of the up to two other targets.</summary>
    public const int MinorDamage = 3;

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource(Slug);

    /// <summary>
    /// Construct Drakuseth with no trigger-manager wiring. The attack burn
    /// trigger is attached for shape observability. This is the overload
    /// <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Creature Create(Player owner) => Create(owner, triggers: null);

    /// <summary>
    /// Construct Drakuseth with optional <see cref="TriggerManager"/> wiring.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="triggers">When supplied, the attack trigger registers so a
    /// <c>CreatureAttacksEvent</c> for Drakuseth lands its ability on the stack
    /// automatically.</param>
    public static Creature Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Legendary
        // Creature — Dragon, {4}{R}{R}{R}, 7/7). No abilities in JSON — the
        // Flying marker + attack burn trigger are layered on below.
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.9 — Flying keyword marker.
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        var attackTrigger = BuildAttackTrigger(card, owner);
        card.AddAbility(attackTrigger);
        triggers?.RegisterTriggeredAbility(attackTrigger);

        return card;
    }

    /// <summary>
    /// Build the attack burn triggered ability (CR 508.1f / 603.1): a 1..1
    /// "any target" (4 damage) and a 0..2 "up to two other targets" (3 damage
    /// each).
    /// </summary>
    private static TriggeredAbility BuildAttackTrigger(Permanent card, Player owner) =>
        new(
            source: card,
            controller: owner,
            condition: Triggers.OnAttackSelf(card),
            effects: new IEffect[]
            {
                Effect.WithContext(
                    $"{CardName}: attacks — {MajorDamage} damage to any target and "
                        + $"{MinorDamage} to each of up to two other targets",
                    DealAttackDamage),
            },
            activeZones: new[] { ZoneType.Battlefield },
            targetRequests: new[]
            {
                // "it deals 4 damage to any target"
                TargetRequest.For(TargetSpec.AnyTarget(), BotIntent.Removal),
                // "and 3 damage to each of up to two other targets" (CR 115.3).
                TargetRequest.For(
                    TargetSpec.Target("any other target", min: 0, max: 2)
                        .DistinctFrom(0) with { Description = "up to two other targets" },
                    BotIntent.Removal),
            });

    private static void DealAttackDamage(ResolutionContext rc)
    {
        // CR 120.3 — all of it is dealt at once; only targets still legal are
        // here (CR 608.2b).
        using var damage = Effects.DamageFunnel.Simultaneously();
        for (var i = 0; i < rc.ChosenTargets.Count; i++)
            foreach (var target in rc.ChosenTargets[i])
                Fx.DealDamageAny(target, i == 0 ? MajorDamage : MinorDamage);
    }
}
