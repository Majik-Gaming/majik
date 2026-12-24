using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Bot.Search;

/// <summary>
/// The bot's choice of X for an instruction that takes a group off the battlefield, the group or its size being X
/// (CR 107.3): a destroy or a return to hand bounded by mana value X, X damage to each (CR 120.3, 704.5g) and
/// -X/-X to each (CR 704.5f). Read from the effect's definition (<see cref="EffectDef.DescribeXGroup"/>), so a card
/// is judged by what it says.
///
/// Each X the bot could pay is judged by what it takes: what the opponents lose, less what the bot gives up, each
/// permanent worth its size and what it does (<see cref="PermanentWorth.Points"/>). The X is the smallest
/// with the best result; when none is better than nothing there is no X, and the card stays in hand. Damage to
/// each player counts only where it ends a game: the smallest X that kills an opponent, and never one that
/// kills the bot without winning.
/// </summary>
internal static class XSweep
{
    /// <summary>What a player dying to the damage is worth, above any board.</summary>
    private const double Kill = 10_000;

    /// <summary>The X to announce; null when no X the bot can pay is worth the card.</summary>
    /// <param name="largest">The largest X it can pay, asked only when some X would be worth it.</param>
    /// <param name="source">A permanent the activation gives up as a cost, or null.</param>
    public static int? Choose(GameContext ctx, Player self, XGroup group, Func<int> largest,
        Func<int, bool> allowed, Permanent? source = null)
    {
        var board = new Board(ctx, self, group, source);
        // Past the last X that takes one more thing, a larger X changes nothing.
        var last = board.LastThatMatters;
        var any = false;
        for (var x = 0; x <= last && !any; x++) any = board.Worth(x) > 0;
        if (!any) return null;

        int? best = null;
        var bestWorth = 0.0;
        var most = Math.Min(largest(), last);
        for (var x = 0; x <= most; x++)
            if (board.Worth(x) is { } worth && worth > bestWorth && allowed(x)) (best, bestWorth) = (x, worth);
        return best;
    }

    /// <summary>What announcing <paramref name="x"/> gains; null when it loses the bot the game.</summary>
    public static double? Worth(GameContext ctx, Player self, XGroup group, int x, Permanent? source = null) =>
        new Board(ctx, self, group, source).Worth(x);

    /// <summary>The group as it stands: from which X each permanent is taken, and what losing it is worth.</summary>
    private sealed class Board
    {
        private readonly List<(int From, double Worth)> _taken = new();
        private readonly List<int> _opposingLife = new();
        private readonly int _ownLife;
        private readonly DamagedPlayers _players;
        private readonly double _source;

        public Board(GameContext ctx, Player self, XGroup group, Permanent? source)
        {
            _players = group.Players;
            _ownLife = self.LifeTotal;
            _source = source is null ? 0 : PermanentWorth.Points(source);
            foreach (var player in ctx.AllPlayers)
            {
                if (!ReferenceEquals(player, self) && !player.HasLost) _opposingLife.Add(player.LifeTotal);
                foreach (var card in player.Zones.Battlefield.GetCards())
                {
                    if (card is not Permanent permanent || !group.Each.Includes(permanent, self)
                        || From(group.Takes, permanent) is not { } from) continue;
                    // The source goes as a cost, taken or not: counted once.
                    if (ReferenceEquals(permanent, source)) continue;
                    var points = PermanentWorth.Points(permanent);
                    _taken.Add((from, ReferenceEquals(permanent.Controller, self) ? -points : points));
                }
            }
        }

        public int LastThatMatters
        {
            get
            {
                var last = 0;
                foreach (var (from, _) in _taken) last = Math.Max(last, from);
                if (_players != DamagedPlayers.None)
                    foreach (var life in _opposingLife) last = Math.Max(last, life);
                return last;
            }
        }

        public double? Worth(int x)
        {
            var worth = -_source;
            foreach (var (from, value) in _taken)
                if (x >= from) worth += value;
            if (_players == DamagedPlayers.None) return worth;
            var killed = 0;
            foreach (var life in _opposingLife)
                if (x >= life) killed++;
            if (_players == DamagedPlayers.Each && x >= _ownLife && killed < _opposingLife.Count) return null;
            return worth + killed * Kill;
        }

        // The smallest X that takes the permanent; null when none does.
        private static int? From(XGroupTakes takes, Permanent permanent) => takes switch
        {
            XGroupTakes.DestroyByManaValue when !CombatAbilities.HasIndestructible(permanent) =>
                permanent.GetEffectiveManaValue(),
            XGroupTakes.ReturnByManaValue => permanent.GetEffectiveManaValue(),
            // CR 120.8 — X = 0 deals no damage.
            XGroupTakes.Damage when permanent is Creature damaged => CombatAbilities.HasIndestructible(permanent)
                ? null : Math.Max(1, damaged.Toughness - damaged.Damage),
            XGroupTakes.Damage => permanent.GetEffectiveLoyalty() is { } loyalty ? Math.Max(1, loyalty) : null,
            XGroupTakes.Shrink when permanent is Creature shrunk => Math.Max(0, shrunk.Toughness),
            _ => null,
        };
    }
}
