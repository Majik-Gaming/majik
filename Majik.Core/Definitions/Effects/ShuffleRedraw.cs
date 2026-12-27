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
    /// <summary>The shuffle the player in <paramref name="slot"/> is told to make; null when there is none.</summary>
    internal virtual ShuffleRedraw? ShuffleOfTarget(int slot) => null;

    /// <summary>Shuffle the named zones into the library, then draw. Null draws one card per card
    /// actually moved to the library and zero specifies a shuffle alone (CR 614.6, 701.24).</summary>
    public sealed record ShuffleRedraw(Drawers? Who, ShuffleSources From, int? Count) : EffectDef
    {
        public int? Count { get; } = Count is < 0 ? throw new ArgumentOutOfRangeException(nameof(Count)) : Count;

        internal override ShuffleRedraw? ShuffleOfTarget(int slot) =>
            Who is Drawers.Target target && target.Slot == slot ? this : null;

        internal override BotIntent Intent => Count == 0 ? BotIntent.None : BotIntent.Draw;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var who = Who is null ? "null" : Who.SourceIn(writer);
            return who is null ? null
                : $"new EffectDef.ShuffleRedraw({who}, ShuffleSources.{From}, {(Count is int n ? DefinitionLiterals.Number(n) : "null")})";
        }

        /// <summary>The cards shuffled in are drawn from too (CR 608.2c), so only a draw beyond them shortens the library.</summary>
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player)
        {
            if (Count is null or 0 || !Players(probe.Context()).Contains(player)) return 0;
            return Math.Max(0, Count.Value - CardsAdded(player, probe.Source));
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
            var game = resolution.Game;
            var named = Players(context);
            var players = ApnapOrdering.By(named, static player => player, game?.AllPlayers ?? named, game?.ActivePlayer);
            if (players.Count == 0) return;

            // CR 101.4, 614.6, 616.1, 903.9b: name the whole event before any move or replacement.
            var moves = new List<ZoneMove>();
            var affected = Count is null ? new Dictionary<ObjectRef, Player>() : null;
            foreach (var player in players)
            {
                var zones = player.Zones;
                if (From != ShuffleSources.Graveyard) Add(zones.Hand.CardsView, player);
                if (From != ShuffleSources.Hand) Add(zones.Graveyard.CardsView, player);
            }

            var counts = affected is null ? null : new Dictionary<Player, int>(ReferenceEqualityComparer.Instance);
            if (moves.Count != 0)
            {
                var zones = context.Controller.Game?.Services.Zones ?? ZoneServiceRegistry.Get(context.Controller)
                    ?? Game.GameBuilder.BuildDetached().Services.Zones;
                if (affected is null)
                    await zones.MoveCardsToAsync(moves, resolution).ConfigureAwait(false);
                else
                    foreach (var move in await zones.MoveCardsReportingAsync(moves, resolution).ConfigureAwait(false))
                        if (move.To == ZoneType.Library && affected.TryGetValue(move.Original, out var player))
                            counts![player] = counts.GetValueOrDefault(player) + 1;
            }

            // CR 701.24d–e, 121.2c: even an empty set shuffles, and every shuffle finishes before the first draw.
            foreach (var player in players)
                if (!player.HasLost) LibraryShuffle.ShuffleLibrary(player, context.SourceName);

            foreach (var player in players)
                if (!player.HasLost && (Count ?? counts!.GetValueOrDefault(player)) is > 0 and var count)
                    await Fx.DrawCardsAsync(player, count, resolution).ConfigureAwait(false);

            void Add(IReadOnlyList<ICard> cards, Player player)
            {
                foreach (var card in cards)
                {
                    moves.Add(new ZoneMove(card, ZoneType.Library));
                    if (affected is not null && card is Card original) affected.Add(original.Ref, player);
                }
            }
        }
    }
}
