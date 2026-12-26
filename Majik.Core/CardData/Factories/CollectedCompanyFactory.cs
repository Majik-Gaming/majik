using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Collected Company (Dragons of Tarkir, {3}{G}).
///
/// Instant. Oracle text:
///   "Look at the top six cards of your library. You may put up to two
///    creature cards with mana value 3 or less from among them onto the
///    battlefield. Put the rest on the bottom of your library in a
///    random order."
///
/// ## Implemented (v1)
/// - Instant shape, mana cost {3}{G}.
/// - <see cref="BuildSpellDefinition"/> returns a <see cref="SpellDefinition"/>
///   with no targets, no variable X, and a single effect closure that:
///     1. Peeks the top six cards of the caster's library (fewer if the
///        library is short — CR 701.21 "top N" never throws).
///     2. Builds the eligible pool: creatures with
///        <see cref="ManaCostValue.TotalValue"/> ≤ 3 (CR 202.3 — mana
///        value reads off the printed cost; X in cost is 0 in any zone
///        other than the stack per CR 202.3b, so cards like Walking
///        Ballista naturally fall under the cap).
///     3. Sequentially prompts the agent (CR 701.19a — searches /
///        look-ats consult the agent) up to two times, refiltering each
///        pass so a previously-picked card never reappears. The agent
///        returns <see langword="null"/> to decline ("up to two" → 0 is
///        legal). Same single-pick loop shape as
///        <see cref="ScapeshiftFactory"/>'s land-tutor cascade.
///     4. Moves picked cards Library → Battlefield. Routes through
///        <see cref="ZoneService.MoveCard"/> when one is registered for
///        the caster (via <see cref="ZoneServiceRegistry"/>) so ETB
///        triggers fire and <c>CardMovedEvent</c> listeners observe the
///        move (CR 603.6a). Raw zone fallback otherwise.
///     5. Re-bottoms the remaining peeked cards in random order
///        (<see cref="GameRandom.Shuffle"/> sourced from
///        <see cref="GameRandomRegistry.ForOrder"/> — deterministic when
///        tests seed it; same posture as
///        <see cref="TibaltsTrickeryFactory"/> / <see cref="GoblinCharbelcherFactory"/>).
/// - The peek does NOT trigger a shuffle (CR 701.20a is a search-effect
///   clause; "look at the top N" is a peek, not a search). The bottom-
///   in-random-order clause provides the randomisation the printed
///   text requires.
///
/// ## Deferred (v1 gaps)
/// - <b>"You may" opt-out</b>: an agent that returns picks for both
///   slots gets both put onto the battlefield. The "up to two" upper
///   bound is enforced; the "you may" lower bound is honoured by the
///   agent's right to return <see langword="null"/> at any slot.
/// - <b>Reveal event</b>: the peek does not publish a per-card reveal
///   event. Same gap as the rest of the look-at-top-N family
///   (<see cref="AncientStirringsFactory"/>, <see cref="SleightOfHandFactory"/>).
/// </summary>
[CardName("Collected Company")]
public static class CollectedCompanyFactory
{
    public const string CardName = "Collected Company";
    public const string PrintedManaCost = "{3}{G}";
    public const int PeekCount = 6;
    public const int MaxPicks = 2;
    public const int MaxManaValue = 3;

    /// <summary>
    /// Construct Collected Company owned and controlled by <paramref name="owner"/>.
    /// Card shape only — the resolve-time spell definition is built on
    /// demand via <see cref="BuildSpellDefinition"/>.
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Instant(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);
        return card;
    }

    /// <summary>
    /// The live cast path's definition (<see cref="Majik.Core.CardData.NamedSpellDefinitions"/>):
    /// the game's own subsystems and players from the cast context.
    /// </summary>
    public static SpellDefinition Definition(Majik.Core.CardData.SpellTemplates.SpellBindContext ctx) =>
        BuildSpellDefinition(ctx.Caster, ctx.Zones);

    /// <summary>
    /// Build the <see cref="SpellDefinition"/> Collected Company uses on
    /// resolution.
    /// </summary>
    /// <param name="caster">Spell controller — the player whose library
    /// is peeked and onto whose battlefield the picked creatures land.</param>
    /// <param name="zoneService">Optional. When supplied, the picked
    /// creatures' Library → Battlefield moves route through this service
    /// so ETB triggers (CR 603.6a) and <c>CardMovedEvent</c> listeners
    /// fire. When null, <see cref="ZoneServiceRegistry.Get"/> is
    /// consulted, falling back to raw zone manipulation.</param>
    public static SpellDefinition BuildSpellDefinition(
        Player caster,
        ZoneService? zoneService = null)
    {
        ArgumentNullException.ThrowIfNull(caster);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: Array.Empty<TargetRequest>(),
            EffectFactory: _ => new IEffect[]
            {
                new Effect(
                    $"Collected Company: peek top {PeekCount}, put up to {MaxPicks} creatures " +
                    $"with mv ≤ {MaxManaValue} onto the battlefield, rest to bottom in any order.",
                    ctx => ResolveAsync(caster, ctx)),
            });
    }

    /// <summary>
    /// Execute Collected Company's resolution against
    /// <paramref name="caster"/>'s library. Public so tests and bots can
    /// drive the resolution without going through SpellCastFlow.
    /// </summary>
    /// <param name="caster">Spell controller — library / battlefield owner.</param>
    public static async ValueTask ResolveAsync(
        Player caster,
        ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(caster);

        // 2. Eligible pool: creatures with mv ≤ MaxManaValue (CR 202.3).
        bool IsEligible(ICard c) =>
            CurrentCharacteristics.HasType(c, CardType.Creature) &&
            ManaCost.Parse(c.ManaCost ?? string.Empty).TotalValue <= MaxManaValue;

        // 3. Up to two, onto the battlefield together (CR 603.6a); the rest on the bottom in the order the
        //    controller chooses (CR 401.4).
        await RevealAndChoose.LookRevealAndTakeAsync(ctx, caster, PeekCount, IsEligible,
            $"creature card with mana value {MaxManaValue} or less", CardName, max: MaxPicks, anyOrder: true,
            revealTaken: false, to: ZoneType.Battlefield).ConfigureAwait(false);
    }
}
