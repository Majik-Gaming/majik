using Majik.Core.Services;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Indomitable Creativity (Aether Revolt, {X}{R}{R}{R}).
///
/// Sorcery. Oracle text:
///   "Destroy X target artifacts and/or creatures. For each permanent
///    destroyed this way, its controller reveals cards from the top of
///    their library until an artifact or creature card is revealed and
///    exiles that card. Those players put the exiled cards onto the
///    battlefield, then shuffle."
/// </summary>
[CardName("Indomitable Creativity")]
public static class IndomitableCreativityFactory
{
    public const string CardName = "Indomitable Creativity";
    public const string PrintedManaCost = "{X}{R}{R}{R}";

    /// <summary>
    /// Construct an Indomitable Creativity sorcery owned and controlled
    /// by <paramref name="owner"/>. Card shape only — the resolve-time
    /// <see cref="SpellDefinition"/> is built on demand via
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
        BuildSpellDefinition(ctx.Players ?? new[] { ctx.Caster });

    /// <summary>
    /// Build the <see cref="SpellDefinition"/> Indomitable Creativity
    /// uses on resolution. <see cref="SpellDefinition.HasVariableX"/> is
    /// true so the engine prompts for X at cast time; the
    /// <see cref="TargetRequest"/> takes exactly X targets.
    /// </summary>
    /// <param name="allPlayers">All players whose battlefields enumerate
    /// candidate targets. Typically <c>Game.Players</c>.</param>
    public static SpellDefinition BuildSpellDefinition(IReadOnlyList<Player> allPlayers)
    {
        ArgumentNullException.ThrowIfNull(allPlayers);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: true,
            TargetRequests: new[]
            {
                TargetRequest.For(
                    TargetSpec.Matching(
                        "X target artifacts and/or creatures",
                        static view => view.Game.AllPlayers
                            .SelectMany(p => p.Zones.Battlefield.GetCards())
                            .Where(c => CurrentCharacteristics.HasType(c, CardType.Artifact) || CurrentCharacteristics.HasType(c, CardType.Creature))
                            .Cast<object>()
                            .ToList(),
                        min: 0, max: int.MaxValue),
                    BotIntent.Removal) with { CountIsX = true },
            },
            EffectFactory: p => new IEffect[]
            {
                new Effect(
                    $"{CardName}: destroy X target artifacts/creatures + reveal-until-permanent per destroyed",
                    async rc => await ResolveAsync(p.Targets.Count == 0
                        ? Array.Empty<object>()
                        : p.Targets[0], rc).ConfigureAwait(false)),
            });
    }

    /// <summary>
    /// Resolve Indomitable Creativity against the supplied chosen
    /// targets. Exposed for direct invocation by tests / bots without
    /// driving the full cast flow.
    ///
    /// Two-pass shape so the reveal loop doesn't re-process targets that
    /// fizzled at the destroy step (CR 608.2b — illegal target → its
    /// share of the rider effect is skipped).
    /// </summary>
    public static async ValueTask<IndomitableCreativityResolution> ResolveAsync(
        IReadOnlyList<object> chosenTargets, ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(chosenTargets);

        // Pass 1 — destroy each chosen target that's still a legal
        // (Artifact or Creature) permanent on the battlefield. Record
        // its controller for the reveal pass.
        var chosen = chosenTargets.OfType<Permanent>()
            .Where(perm => perm.Zone == ZoneType.Battlefield
                && (CurrentCharacteristics.HasType(perm, CardType.Artifact) || CurrentCharacteristics.HasType(perm, CardType.Creature)) && perm.Controller != null)
            .Select(perm => (Permanent: perm, Controller: perm.Controller!)).ToList();

        // CR 701.8 — they are destroyed together; indestructible (CR 702.12) and
        // regeneration (CR 701.15) count. Only what left was "destroyed this way".
        await Fx.MoveToGraveyardAsync(chosen.Select(c => c.Permanent).ToList(), ZoneMoveReason.Destroy, ctx).ConfigureAwait(false);
        chosen.RemoveAll(c => c.Permanent.Zone == ZoneType.Battlefield);
        var destroyed = chosen.Select(c => c.Permanent).ToList();
        var controllers = chosen.Select(c => c.Controller).ToList();

        // Each destroyed permanent's controller reveals in turn and exiles the card found, so a second
        // reveal by the same player looks past it.
        var reveals = controllers.Select(RevealUntilPermanent).ToList();

        // "Those players put the exiled cards onto the battlefield": together, each under the player who exiled it.
        await ZoneService.PutOntoBattlefieldAsync(
            [.. reveals.Zip(controllers)
                .Where(static r => r.First.Hit is { Zone: ZoneType.Exile })
                .Select(static r => new ZoneMove(r.First.Hit!, ZoneType.Battlefield, r.Second) { ExpectedObject = (r.First.Hit as Card)?.Ref })],
            ctx).ConfigureAwait(false);

        // "then shuffle".
        foreach (var player in controllers.Distinct()) LibraryShuffle.ShuffleLibrary(player, "indomitable-creativity");

        return new IndomitableCreativityResolution(destroyed, reveals);
    }

    /// <summary>Rule 701.20a: <paramref name="player"/> reveals cards from the top of their library until an artifact
    /// or creature card (a Siege is neither), and exiles that card. The others stay where they are.</summary>
    public static RevealEvent RevealUntilPermanent(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);

        var (showing, revealed, hits) = RevealAndChoose.RevealUntil(player,
            static card => CurrentCharacteristics.HasType(card, CardType.Artifact) || CurrentCharacteristics.HasType(card, CardType.Creature), CardName);
        using var shown = showing;
        var hit = hits.FirstOrDefault(shown.Shows);
        if (hit is not null)
        {
            revealed.Remove(hit);
            ZoneService.MoveNonbattlefieldCards([hit], ZoneType.Exile);
        }
        return new RevealEvent(revealed, hit);
    }

    /// <summary>
    /// CR 110.4 — a "permanent card" is one whose types intersect the
    /// permanent type roster (Creature, Artifact, Enchantment, Land,
    /// Planeswalker, Battle); this one is also nonland. The reveal-until
    /// clause doesn't use it: that names an artifact or creature card.
    /// </summary>
    public static bool IsNonlandPermanentCard(ICard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return Majik.Core.Cards.CurrentCharacteristics.IsNonlandPermanentCard(card);
    }

    /// <summary>
    /// Observation record for one reveal-until-permanent loop —
    /// the peeled-but-not-hit cards (lands / instants / sorceries seen
    /// before the terminator) and the nonland permanent card that
    /// terminated the loop (null when the library ran dry first).
    /// </summary>
    public sealed record RevealEvent(IReadOnlyList<ICard> Peeled, ICard? Hit);

    /// <summary>
    /// Observation record for one Indomitable Creativity resolution —
    /// the destroyed permanents (legal + actually moved to graveyard)
    /// and the matching reveal events. <c>Destroyed[i]</c> aligns with
    /// <c>Reveals[i]</c>.
    /// </summary>
    public sealed record IndomitableCreativityResolution(
        IReadOnlyList<Permanent> Destroyed,
        IReadOnlyList<RevealEvent> Reveals);
}
