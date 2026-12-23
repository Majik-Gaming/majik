using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Relic of Progenitus (Shards of Alara / reprints).
///
/// Artifact — {1}. Oracle text:
///   "{T}: Target player exiles a card from their graveyard.
///    {1}, Exile Relic of Progenitus: Exile all cards from all graveyards.
///    Draw a card."
/// </summary>
[CardName("Relic of Progenitus")]
public static class RelicOfProgenitusFactory
{
    public const string CardName = "Relic of Progenitus";

    /// <summary>
    /// Construct Relic of Progenitus. The second activated ability's "exile
    /// all cards from all graveyards" sweep reads every player from the LIVE
    /// resolution context (<c>ctx.Game.AllPlayers</c>) at resolution — no
    /// captured player resolver, so it is correct on the production routed
    /// build (mirrors #2551). With no live game context the sweep falls back to
    /// the controller's graveyard (shape-only paths). This is the overload
    /// <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var relic = new Artifact(CardName, "{1}");
        relic.SetOwner(owner);
        relic.SetController(owner);

        // ----------------------------------------------------------------
        // First ability: {T}: Target player exiles a card from their graveyard.
        //
        // CR 605 — not a mana ability (exile effect, goes on the stack).
        // Cost: tap (AdditionalCost.Tap).
        // Target: 1..1 TargetRequest "target player".
        // On resolve: auto-pick first card from target player's graveyard
        // and exile it (v1 deterministic; real agent-pick deferred).
        // ----------------------------------------------------------------
        ActivatedAbility? tapAbility = null;
        var tapEffect = new Effect(
            "Relic of Progenitus: target player exiles a card from their graveyard",
            async ctx =>
            {
                if (tapAbility?.ChosenTargets is not [[Player targetPlayer, ..], ..]) return;

                var cards = targetPlayer.Zones.Graveyard.GetCards().ToList();
                if (cards.Count == 0) return;

                // The target player chooses which of their cards they exile.
                var chosen = cards.Count > 1 && ctx.Decisions.IsSeated(targetPlayer)
                    ? await ctx.Decisions.FromPileAsync(
                        targetPlayer, cards, "card in your graveyard to exile", BotIntent.None, ctx.Ct).ConfigureAwait(false)
                    : cards[0];

                Majik.Core.Services.ZoneService.MoveNonbattlefieldCards([chosen], ZoneType.Exile);
            });

        tapAbility = new ActivatedAbility(
            source: relic,
            controller: owner,
            costs: new ICost[]
            {
                AdditionalCost.Tap(relic),
            },
            effects: new IEffect[] { tapEffect },
            targetRequests: new[]
            {
                TargetRequest.For(TargetSpec.Player()),
            }) { ExilesGraveyardCards = true };

        relic.AddAbility(tapAbility);

        // "{1}, Exile this artifact: Exile all graveyards. Draw a card."
        var sweepEffect = new Effect(
            "Relic of Progenitus: exile all graveyards, draw a card",
            ctx =>
            {
                // Every player of the game this resolves in; with no game, the controller.
                var players = ctx.Game?.AllPlayers
                    ?? (IReadOnlyList<Player>)new[] { ctx.YouOf(owner) };

                var cards = ApnapOrdering.PlayersThisTurn(players)
                    .SelectMany(player => player.Zones.Graveyard.GetCards());
                Majik.Core.Services.ZoneService.MoveNonbattlefieldCards(cards, ZoneType.Exile);

                Fx.DrawCards(ctx.YouOf(owner), 1);
                return ValueTask.CompletedTask;
            });

        var sweepAbility = new ActivatedAbility(
            source: relic,
            controller: owner,
            costs: new ICost[]
            {
                new ManaCostCost("{1}"),
                new ExileSelfCost(relic),
            },
            effects: new IEffect[] { sweepEffect }) { ExilesGraveyardCards = true };

        relic.AddAbility(sweepAbility);

        return relic;
    }
}
