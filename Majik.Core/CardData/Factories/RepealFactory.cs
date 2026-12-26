using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Repeal (Ravnica: City of Guilds, {X}{U}).
///
/// Instant. Oracle text (verified against Scryfall 2026-06-02):
///   "Return target nonland permanent with mana value X to its owner's hand.
///    Draw a card."
///
/// Repeal is the X-scaled, single-target bounce-cantrip cousin of
/// <see cref="EchoingTruthFactory"/>: it shares the "return target nonland
/// permanent to its owner's hand" core (CR 701.10) but (a) hits a SINGLE
/// permanent rather than sweeping all same-name copies, (b) restricts the
/// legal target to one whose mana value equals the cast X (CR 115.4), and
/// (c) adds a Peek-style cantrip draw (CR 121.1).
///
/// ## Implemented (v1)
/// - <b>Instant shape</b> at printed cost {X}{U}. The base shape
///   (name / Instant type / {X}{U} cost) is materialised from the embedded
///   JSON definition (<c>repeal.json</c>) via
///   <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
///   <see cref="CardDefinitionFactory.Build"/> — same posture as
///   <see cref="EchoingTruthFactory"/>.
/// - <b>HasVariableX</b> — the <see cref="SpellDefinition"/> sets
///   <see cref="SpellDefinition.HasVariableX"/> true so the cast flow prompts
///   for X as Repeal is cast (CR 601.2f). The chosen X arrives at resolution
///   as <see cref="ChosenSpellParams.X"/>.
/// - The target is a nonland permanent whose mana value equals the announced X (CR 601.2b-c, 608.2b).
/// - <b>...to its owner's hand</b> — on resolution the single target is
///   returned to its owner's hand (CR 701.10) via raw zone manipulation,
///   mirroring <see cref="EchoingTruthFactory.ReturnToOwnersHand"/>.
/// - <b>Draw a card</b> — a Peek-style top-of-library draw for the caster
///   (CR 121.1); an empty library flags the SBA-driven loss (CR 704.5b) via
///   <see cref="Player.MarkTriedToDrawFromEmptyLibrary"/>.
///
/// ## Rules notes
/// - <b>Single target, no sweep.</b> Unlike Echoing Truth, Repeal returns only
///   the one chosen permanent.
/// - <b>All-or-nothing fizzle (CR 608.2b).</b> Repeal has exactly one target.
///   If at resolution that target is illegal (off the battlefield, now a land,
///   or mana value != X) the spell has no legal targets and does not resolve —
///   so NEITHER the bounce NOR the cantrip draw happens. The draw guard mirrors
///   <see cref="PeekFactory"/>'s fizzle posture: the draw is part of the same
///   non-resolving spell, not an independent instruction.
/// </summary>
[CardName("Repeal")]
public static class RepealFactory
{
    public const string CardName = "Repeal";

    /// <summary>JSON slug for the embedded base-shape definition.</summary>
    public const string Slug = "repeal";

    /// <summary>
    /// Materialise the Instant card shape (name / Instant / {X}{U}) from the
    /// embedded JSON definition. Resolve behaviour (return target nonland
    /// permanent with mana value X to its owner's hand, then draw) is built on
    /// demand via <see cref="BuildDefinition"/>, mirroring
    /// <see cref="EchoingTruthFactory"/>.
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var built = CardDefinitionFactory.Build(definition, owner);
        if (built is not Instant card)
        {
            throw new InvalidOperationException(
                $"Expected '{CardName}' to materialise as an Instant but got "
                + $"'{built.GetType().Name}'.");
        }

        return card;
    }

    /// <summary>
    /// Build the "return target nonland permanent with mana value X to its
    /// owner's hand; draw a card" <see cref="SpellDefinition"/>. On resolve:
    /// <list type="number">
    ///   <item>CR 608.2b re-check: the target must still be a nonland
    ///     <see cref="Permanent"/> on the Battlefield whose mana value equals
    ///     the cast X (CR 115.4); otherwise the target is illegal, the spell
    ///     does not resolve, and neither the bounce nor the draw happens.</item>
    ///   <item>CR 701.10 — return the target to its owner's hand.</item>
    ///   <item>CR 121.1 — the caster draws a card.</item>
    /// </list>
    /// </summary>
    /// <param name="caster">The Repeal spell's controller — the player who
    /// draws the cantrip card.</param>
    /// <param name="targetResolver">Maps the agent-supplied raw target token to
    /// the live engine object. Pass <c>o =&gt; o</c> for tests that hand
    /// permanents directly.</param>
    /// <summary>The live cast path's definition (<see cref="NamedSpellDefinitions"/>):
    /// without it a template that ignores X bound Repeal (#3961).</summary>
    public static SpellDefinition Definition(SpellTemplates.SpellBindContext ctx) =>
        BuildDefinition(ctx.Caster, ctx.Resolver, ctx.Zones);

    public static SpellDefinition BuildDefinition(
        Player caster,
        Func<object, object> targetResolver,
        Majik.Core.Services.ZoneService? zones = null)
    {
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(targetResolver);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: true,
            TargetRequests: new[]
            {
                TargetRequest.For(
                    new TargetSpec(Selector.Permanents(!ObjectFilter.Is(CardType.Land)).WithAnnouncedManaValue(),
                        1, 1, TargetRules.None) { Description = "target nonland permanent with mana value X" },
                    BotIntent.Bounce),
            },
            EffectFactory: chosen =>
            {
                var x = chosen.X ?? 0;
                var raw = targetResolver(chosen.Targets[0][0]);

                return new IEffect[]
                {
                    new Effect(
                        $"{CardName}: return target nonland permanent with mana value {x} "
                        + "to its owner's hand, then draw a card.",
                        async rc => await ResolveAsync(raw, x, caster, zones, rc).ConfigureAwait(false)),
                };
            });
    }

    private static async ValueTask ResolveAsync(object resolved, int x, Player caster, Majik.Core.Services.ZoneService? zones, ResolutionContext rc)
    {
        // CR 608.2b — resolution-time legality re-check. Repeal has exactly one
        // target; if it is illegal the spell does not resolve at all, so the
        // cantrip draw is skipped too (the draw is part of the same
        // non-resolving spell, not an independent instruction).
        if (resolved is not Permanent target) return;
        if (target.Zone != ZoneType.Battlefield) return;
        if (CurrentCharacteristics.HasType(target, CardType.Land)) return;
        if (target.GetEffectiveManaValue() != x) return;

        // CR 701.10 — return the single target to its owner's hand, through
        // the zone service so the move is announced and replacements apply.
        await Fx.BounceToHandAsync(target, rc, zones).ConfigureAwait(false);

        // CR 608.2c, 121.6 — finish the bounce before the draw.
        await Fx.DrawCardsAsync(rc.YouOf(caster), 1, rc).ConfigureAwait(false);
    }
}
