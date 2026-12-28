using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>Who acts, and therefore whose zone supplies that player's choice (CR 109.5, 608.2d).</summary>
public enum ZoneCardChoosers { You, EachPlayer, EachOpponent }

public abstract partial record EffectDef
{
    /// <summary>Each indicated player chooses a card from their zone at resolution. The choices come before one
    /// simultaneous exile (CR 101.4, 608.2d, 701.13a). A choice from a public zone is visible to later choosers.</summary>
    public sealed record EachPlayerExiles(ZoneCardChoosers Who, ZoneType From, bool Optional = false) : EffectDef
    {
        public ZoneType From { get; } = From is ZoneType.Graveyard or ZoneType.Hand
            ? From : throw new ArgumentOutOfRangeException(nameof(From));

        /// <summary>CR 607.2a: record the actual exile objects for a linked ability of this source.</summary>
        public bool ForLinked { get; init; }

        internal override bool RecordsExile => ForLinked;
        internal override EffectDef WithExileRecorded(bool recorded) => this with { ForLinked = recorded };

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            writer.Namespaces.Add("Majik.Core.Zones");
            var optional = Optional ? ", Optional: true" : "";
            var linked = ForLinked ? " { ForLinked = true }" : "";
            return $"new EffectDef.EachPlayerExiles(ZoneCardChoosers.{Who}, ZoneType.{From}{optional}){linked}";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            if (resolution.Game is null || context.Controller.Game is not { } game) return;
            var players = Who switch
            {
                ZoneCardChoosers.EachPlayer => EachPlayer.Of(resolution),
                ZoneCardChoosers.EachOpponent => EachPlayer.OpponentsOf(resolution, context.Controller),
                _ => new[] { context.Controller },
            };
            var choices = await EachPlayer.ChooseAsync<ICard?>(resolution, players,
                (player, earlier) => Offer(context, player, earlier)).ConfigureAwait(false);

            var moves = new List<ZoneMove>(choices.Count);
            foreach (var (player, answer) in choices)
            {
                if (!player.HasLost && answer is Card card && card.Zone == From && card.Owner == player)
                    moves.Add(new ZoneMove(card, ZoneType.Exile) { ExpectedObject = card.Ref });
            }
            if (moves.Count == 0) return;

            var committed = await game.Services.Zones.MoveCardsReportingAsync(moves, resolution).ConfigureAwait(false);
            if (!ForLinked || context.Source is not Card source) return;

            // CR 400.7, 607.2a, 614.6: use only this batch's committed exile objects that are still in exile.
            var byOriginal = moves.ToDictionary(move => move.ExpectedObject!.Value, move => (Card)move.Card);
            foreach (var move in committed)
                if (move.To == ZoneType.Exile && move.Result is { } result
                    && byOriginal.TryGetValue(move.Original, out var card)
                    && card.Zone == ZoneType.Exile && card.Ref == result)
                    resolution.RecordExiledWith(source, card);
        }

        private ChooseOne<ICard>? Offer(EffectContext context, Player player, IReadOnlyList<Answered<ICard?>> earlier)
        {
            var zone = player.Zones.GetZone(From);
            if (player.HasLost || zone.CardsView.Count == 0) return null;
            var cards = zone.CardsView.Where(card => card is Card and not Permanent { IsToken: true }).ToArray();
            if (cards.Length == 0) return null;

            var place = From == ZoneType.Graveyard ? "graveyard" : "hand";
            var prompt = $"Choose a card from your {place} to exile";
            if (From == ZoneType.Graveyard && earlier.Count > 0)
            {
                // CR 101.4a–b: graveyard choices are public. Choices from a hidden hand stay hidden.
                var named = string.Join(", ", earlier.Where(answer => answer.Answer is not null && !answer.Player.HasLost)
                    .Select(answer => $"{answer.Player.Name} chose {answer.Answer!.Name}"));
                if (named.Length > 0) prompt += $" ({named})";
            }
            var intent = From == ZoneType.Graveyard ? BotIntent.GiveUpGraveyardCard : BotIntent.Discard;
            // CR 702.26d: a phased-out source still records the card, but its linked ability can't be counted on now.
            if (From == ZoneType.Graveyard && Optional && ForLinked
                && context.Source is Permanent { IsPresentOnBattlefield: true } source && source.Controller == player
                && !context.Resolution.SourceHasLeft(source))
                intent |= BotIntent.StoreLinkedCreature;

            return new ChooseOne<ICard>(player, new DecisionContext(From == ZoneType.Hand ? DecisionReason.FromHand : DecisionReason.FromPile, prompt)
            {
                View = context.Resolution.Game?.AsSeenBy(player),
                SourceName = context.SourceName,
                Intent = intent,
            }, cards, Optional);
        }
    }
}
