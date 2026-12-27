using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public enum ShuffleSources
{
    Hand,
    Graveyard,
    HandAndGraveyard,
}

public abstract partial record EffectDef
{
    /// <summary>Shuffle the named zones into the library, then draw. Null draws one card per card
    /// actually moved to the library and zero specifies a shuffle alone (CR 614.6, 701.24).</summary>
    public sealed record ShuffleRedraw(Drawers? Who, ShuffleSources From, int? Count) : EffectDef
    {
        public int? Count { get; } = Count is < 0 ? throw new ArgumentOutOfRangeException(nameof(Count)) : Count;

        internal override BotIntent Intent => Count == 0 ? BotIntent.None : BotIntent.Draw;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var who = Who is null ? "null" : Who.SourceIn(writer);
            return who is null ? null
                : $"new EffectDef.ShuffleRedraw({who}, ShuffleSources.{From}, {(Count is int n ? DefinitionLiterals.Number(n) : "null")})";
        }

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player)
        {
            if (Count == 0 || !Players(probe.Context()).Contains(player)) return 0;
            return Count ?? CardsAdded(player, probe.Source);
        }

        internal int CardsAdded(Player player, ICard spell)
        {
            var hand = From == ShuffleSources.Graveyard ? 0
                : player.Zones.Hand.Count - (spell.Zone == ZoneType.Hand && spell.Owner == player ? 1 : 0);
            var graveyard = From == ShuffleSources.Hand ? 0
                : player.Zones.Graveyard.Count - (spell.Zone == ZoneType.Graveyard && spell.Owner == player ? 1 : 0);
            return hand + graveyard;
        }

        private IReadOnlyList<Player> Players(EffectContext context) => Who switch
        {
            null => context.Controller.HasLost ? [] : [context.Controller],
            Drawers.Each { Group: DamagedPlayers.Each } => context.Resolution.Game is null
                ? EachPlayer.Of(context.Resolution, [.. context.Scope.Players]) : EachPlayer.Of(context.Resolution),
            Drawers.Each { Group: DamagedPlayers.Opponents } when context.Resolution.Game is not null
                => EachPlayer.OpponentsOf(context.Resolution, context.Controller),
            _ => Who.Resolve(context),
        };

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var players = Players(context);
            if (players.Count == 0) return;

            // CR 101.4, 614.6, 616.1, 903.9b: name the whole event before any move or replacement.
            var moves = new List<ZoneMove>();
            var affected = Count is null ? new Dictionary<ObjectRef, int>() : null;
            for (var i = 0; i < players.Count; i++)
            {
                var zones = players[i].Zones;
                if (From != ShuffleSources.Graveyard) Add(zones.Hand.CardsView, i);
                if (From != ShuffleSources.Hand) Add(zones.Graveyard.CardsView, i);
            }

            var counts = affected is null ? null : new int[players.Count];
            if (moves.Count != 0)
            {
                var zones = context.Controller.Game?.Services.Zones ?? ZoneServiceRegistry.Get(context.Controller)
                    ?? Game.GameBuilder.BuildDetached().Services.Zones;
                if (affected is null)
                    await zones.MoveCardsToAsync(moves, resolution).ConfigureAwait(false);
                else
                    foreach (var move in await zones.MoveCardsReportingAsync(moves, resolution).ConfigureAwait(false))
                        if (move.To == ZoneType.Library && affected.TryGetValue(move.Original, out var seat))
                            counts![seat]++;
            }

            // CR 701.24d–e, 121.2c: even an empty set shuffles, and every shuffle finishes before the first draw.
            foreach (var player in players)
                if (!player.HasLost) LibraryShuffle.ShuffleLibrary(player, context.SourceName);

            for (var i = 0; i < players.Count; i++)
                if ((Count ?? counts![i]) is > 0 and var count && !players[i].HasLost)
                    await Fx.DrawCardsAsync(players[i], count, resolution).ConfigureAwait(false);

            void Add(IReadOnlyList<ICard> cards, int seat)
            {
                foreach (var card in cards)
                {
                    moves.Add(new ZoneMove(card, ZoneType.Library));
                    if (affected is not null && card is Card original) affected.Add(original.Ref, seat);
                }
            }
        }
    }
}
