using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Sleep (Seventh Edition / reprints, {2}{U}{U}).
///
/// Sorcery. Oracle text:
///   "Tap all creatures target player controls. Those creatures don't
///    untap during that player's next untap step."
///
/// ## Implemented (v1)
/// - Sorcery shape, mana cost {2}{U}{U}, owner/controller wired.
/// - <b>SpellDefinition</b> (via <see cref="BuildSpellDefinition"/>) declares
///   one 1..1 "target player" <see cref="TargetRequest"/>. On resolution:
///     1. Enumerate every <see cref="Creature"/> the target player controls on
///        the battlefield (CR 608.2b — other zones are ignored).
///     2. Tap them together (CR 701.21a).
///     3. Those creatures don't untap during the target player's next untap
///        step
///        (<see cref="UntapStepRestrictions.SkipNextUntapStepOf(Permanent, Player)"/>, CR 502.3,
///        611.2b): that player's step only, and the untap step ends it.
///
/// ## Deferred (v1 gaps)
/// - <b>Choose-time legality filter</b>: <see cref="TargetRequest.LegalCandidates"/>
///   is empty — production callers wanting agent-side filtering populate it
///   themselves (same posture as Thoughtseize / Solitude).
/// </summary>
[CardName("Sleep")]
public static class SleepFactory
{
    public const string CardName = "Sleep";
    public const string PrintedManaCost = "{2}{U}{U}";

    /// <summary>
    /// Construct a Sleep sorcery owned and controlled by
    /// <paramref name="owner"/>. Card shape only — the resolve-time
    /// target request + tap + skip-untap body is built on demand via
    /// <see cref="BuildSpellDefinition"/>.
    /// </summary>
    public static Sorcery Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Sorcery(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);
        return card;
    }

    /// <summary>
    /// The live cast path's definition (<see cref="Majik.Core.CardData.NamedSpellDefinitions"/>):
    /// the game's own subsystems and players from the cast context.
    /// </summary>
    public static SpellDefinition Definition(Majik.Core.CardData.SpellTemplates.SpellBindContext ctx) =>
        BuildSpellDefinition(ctx.Caster);

    /// <summary>
    /// Build the <see cref="SpellDefinition"/> used when Sleep is cast.
    ///
    /// Single 1..1 "target player" request. On resolution: tap each
    /// creature the target player controls (CR 701.21a); they don't untap
    /// during that player's next untap step (CR 502.3).
    /// </summary>
    /// <param name="caster">Cast-time controller. Used for "target player"
    /// resolution; may be null in shape tests.</param>
    public static SpellDefinition BuildSpellDefinition(Player? caster)
    {
        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: new[]
            {
                TargetRequest.For(TargetSpec.Player()),
            },
            EffectFactory: chosen =>
            {
                var raw = chosen.Targets[0][0];
                return new IEffect[]
                {
                    new Effect(
                        $"{CardName}: tap all creatures target player controls; they skip their controller's next untap step",
                        () => Resolve(raw, chosen.Caster ?? caster)),
                };
            });
    }

    // -----------------------------------------------------------------------
    // Resolution
    // -----------------------------------------------------------------------

    private static void Resolve(object raw, Player? caster)
    {
        // CR 608.2b — illegal-target check at resolution.
        if (raw is not Player target) return;

        // Enumerate all creatures the target player currently controls on
        // the battlefield (CR 608.2b — only battlefield permanents are in scope).
        var creatures = target.Zones.Battlefield
            .GetCards()
            .Creatures()
            .ToList();

        using (Majik.Core.Primitives.Fx.ChangeTogether(target))
        {
            // CR 701.21a — tap them together (no-op for a tapped one; the
            // restriction applies regardless).
            foreach (var creature in creatures) Majik.Core.Primitives.Fx.Tap(creature, caster);
        }

        // "Those creatures don't untap during that player's next untap step."
        foreach (var creature in creatures) UntapStepRestrictions.SkipNextUntapStepOf(creature, target);
    }
}
