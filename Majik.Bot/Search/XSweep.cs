using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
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
/// each player counts only where it kills: an X that kills every opponent is best, the smallest such; none that
/// kills the bot too, which at best draws (CR 104.4a). Nor one whose life, dealt or paid, leaves the bot to die to
/// the creatures the opponents would still have, when it was safe from them before.
/// </summary>
internal static class XSweep
{
    /// <summary>What a player dying to the damage is worth, above any board.</summary>
    private const double Kill = 10_000;

    /// <summary>The X to announce; null when no X the bot can pay is worth the card.</summary>
    /// <param name="largest">The largest X it can pay, asked only when some X would be worth it.</param>
    /// <param name="source">A permanent the activation gives up as a cost, or null.</param>
    /// <param name="paysLife">Whether X is also life the bot pays.</param>
    /// <param name="of">The permanent whose ability it is, which the group may ask about.</param>
    public static int? Choose(GameContext ctx, Player self, XGroup group, Func<int> largest,
        Func<int, bool> allowed, Permanent? source = null, bool paysLife = false, Permanent? of = null)
    {
        var board = new Board(ctx, self, group, source, paysLife, of);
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
    public static double? Worth(GameContext ctx, Player self, XGroup group, int x, bool paysLife = false) =>
        new Board(ctx, self, group, null, paysLife, null).Worth(x);

    /// <summary>The group as it stands: from which X each permanent is taken, and what losing it is worth.</summary>
    private sealed class Board
    {
        private readonly List<(int From, double Worth)> _taken = new();
        // Each opponent's creatures: what each deals in combat, and from which X it is gone.
        private readonly List<(int Life, List<(int? From, int Power)> Attackers)> _opponents = new();
        private readonly int _ownLife;
        private readonly bool _costsLife;
        private readonly bool _safeNow;
        private readonly bool _hitsOpponents;
        private readonly double _source;
        // "Mana value X" takes a permanent at one X only; "X or less" at every larger one too.
        private readonly bool _exactly;

        public Board(GameContext ctx, Player self, XGroup group, Permanent? source, bool paysLife, Permanent? of)
        {
            _exactly = group.Takes == XGroupTakes.DestroyByExactManaValue;
            _ownLife = self.LifeTotal;
            _costsLife = paysLife || group.Players is DamagedPlayers.Each or DamagedPlayers.You;
            _hitsOpponents = group.Players is DamagedPlayers.Each or DamagedPlayers.Opponents;
            _source = source is null ? 0 : PermanentWorth.Points(source);
            foreach (var player in ctx.AllPlayers)
            {
                var attackers = new List<(int? From, int Power)>();
                if (!ReferenceEquals(player, self) && !player.HasLost) _opponents.Add((player.LifeTotal, attackers));
                foreach (var card in player.Zones.Battlefield.GetCards())
                {
                    if (card is not Permanent permanent) continue;
                    var gone = group.Each.Includes(permanent, self, of) ? From(group.Takes, permanent) : null;
                    if (_costsLife && permanent.IsEffectivelyCreature()) attackers.Add((gone, permanent.CombatDamagePower()));
                    if (gone is not { } from) continue;
                    // The source goes as a cost, taken or not: counted once.
                    if (ReferenceEquals(permanent, source)) continue;
                    var points = PermanentWorth.Points(permanent);
                    _taken.Add((from, ReferenceEquals(permanent.Controller, self) ? -points : points));
                }
            }
            _safeNow = _ownLife > _opponents.Sum(o => o.Attackers.Sum(a => a.Power));
        }

        public int LastThatMatters
        {
            get
            {
                var last = 0;
                foreach (var (from, _) in _taken) last = Math.Max(last, from);
                if (_hitsOpponents)
                    foreach (var (life, _) in _opponents) last = Math.Max(last, life);
                return last;
            }
        }

        public double? Worth(int x)
        {
            var worth = -_source;
            foreach (var (from, value) in _taken)
                if (Takes(x, from)) worth += value;
            var left = _ownLife - (_costsLife ? x : 0);
            if (left <= 0) return null;
            var killed = 0;
            var facing = 0;
            foreach (var (life, attackers) in _opponents)
            {
                if (_hitsOpponents && x >= life)
                {
                    killed++;
                    continue;
                }
                foreach (var (from, power) in attackers)
                    if (from is not { } gone || !Takes(x, gone)) facing += power;
            }
            // Every opponent dead is the game: nothing on the board adds to it.
            if (killed == _opponents.Count) return killed * Kill;
            if (_costsLife && x > 0 && _safeNow && left <= facing) return null;
            return worth + killed * Kill;
        }

        private bool Takes(int x, int from) => _exactly ? x == from : x >= from;

        // The smallest X that takes the permanent; null when none does.
        private static int? From(XGroupTakes takes, Permanent permanent) => takes switch
        {
            XGroupTakes.DestroyByManaValue or XGroupTakes.DestroyByExactManaValue
                when !ShieldCounter.SurvivesDestroy(permanent) => permanent.GetEffectiveManaValue(),
            XGroupTakes.ReturnByManaValue => permanent.GetEffectiveManaValue(),
            // CR 120.8 — X = 0 deals no damage.
            XGroupTakes.Damage when permanent.IsEffectivelyCreature() => CombatAbilities.HasIndestructible(permanent)
                ? null : Math.Max(1, permanent.GetEffectiveToughness() - permanent.MarkedDamage),
            XGroupTakes.Damage => permanent.GetEffectiveLoyalty() is { } loyalty ? Math.Max(1, loyalty) : null,
            // CR 704.5f, 704.5g — toughness 0, or damage already dealt that is now lethal.
            XGroupTakes.Shrink when permanent.IsEffectivelyCreature() => Math.Max(0, permanent.GetEffectiveToughness()
                - (CombatAbilities.HasIndestructible(permanent) ? 0 : permanent.MarkedDamage)),
            _ => null,
        };
    }
}
