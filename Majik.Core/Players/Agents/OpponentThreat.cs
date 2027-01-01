using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Services;

namespace Majik.Core.Players.Agents;

/// <summary>
/// How much of a threat each opponent is to a bot (#4784, Commander design
/// 5.2). One score, used by every bot policy that has to pick an opponent, from
/// public information only: the opponent's board, life, number of cards in
/// hand, the combat damage their commanders have dealt to the bot, and whether
/// their board can kill the bot now. No memory, no politics, no difference
/// between a human and a bot seat, and no randomness: a tie goes to the player
/// whose turn comes sooner after the bot's.
/// <para>
/// With one opponent every answer here is that opponent.
/// </para>
/// </summary>
public static class OpponentThreat
{
    /// <summary>Added when the opponent can win soon: it outranks any board.</summary>
    private const double WinsSoon = 1000;

    private const double PerPower = 1.0;
    private const double PerToughness = 0.5;
    private const double PerLoyalty = 1.0;
    private const double PerOtherPermanent = 1.0;
    private const double PerLand = 0.5;
    private const double PerCardInHand = 1.5;
    private const double PerLife = 0.1;
    private const double PerCommanderDamage = 0.75;

    /// <summary>One opponent and its score; higher is more of a threat.</summary>
    public readonly record struct Rating(Player Opponent, double Score);

    /// <summary>What combat damage does to a player's chance of losing: the
    /// life it takes and the poison counters it gives.</summary>
    public readonly record struct Harm(int Life, int Poison)
    {
        public static Harm operator +(Harm a, Harm b) => new(a.Life + b.Life, a.Poison + b.Poison);

        /// <summary>CR 704.5a — the life this takes is all
        /// <paramref name="player"/> has.</summary>
        public bool TakesTheLastLife(Player player) => OpponentThreat.TakesTheLastLife(player, Life);

        /// <summary>CR 704.5c — with the counters <paramref name="player"/>
        /// already has, these are enough.</summary>
        public bool PoisonsOut(Player player) =>
            Poison > 0 && player.PoisonCounters + Poison >= Player.LethalPoisonCounters;

        public bool Kills(Player player) => TakesTheLastLife(player) || PoisonsOut(player);
    }

    internal static bool TakesTheLastLife(Player player, int amount) => amount > 0 && amount >= player.LifeTotal;

    internal static bool HasLessLife(Player player, Player other) => player.LifeTotal < other.LifeTotal;

    /// <summary>The threat <paramref name="opponent"/> is to
    /// <paramref name="self"/>. Always positive for a player still in the game.</summary>
    public static double Score(Player self, Player opponent)
    {
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(opponent);

        var score = PerLife * Math.Max(1, opponent.LifeTotal) + PerCardInHand * opponent.Zones.Hand.Count;
        foreach (var card in opponent.Zones.Battlefield.GetCards())
        {
            if (card is not Permanent permanent) continue;
            if (permanent.IsEffectivelyCreature())
            {
                score += PerPower * permanent.CombatDamagePower()
                    + PerToughness * Math.Max(0, permanent.GetEffectiveToughness());
            }
            else if (permanent.IsEffectivePlaneswalker())
            {
                score += PerLoyalty * Math.Max(0, permanent.GetEffectiveLoyalty() ?? 0);
            }
            else
            {
                score += CurrentCharacteristics.HasType(permanent, Cards.Types.CardType.Land) ? PerLand : PerOtherPermanent;
            }
        }

        score += PerCommanderDamage * CommanderDamageFrom(opponent, self);
        return CanWinSoon(self, opponent) ? score + WinsSoon : score;
    }

    /// <summary>
    /// Whether <paramref name="opponent"/>'s board as it stands kills
    /// <paramref name="self"/> with one unblocked attack: by damage (CR 704.5a),
    /// by poison counters (CR 704.5c) or by one commander's combat damage
    /// (CR 704.6c). Defender stops each creature unless an effect grants permission
    /// (CR 702.3b). Tapped creatures untap first.
    /// </summary>
    public static bool CanWinSoon(Player self, Player opponent)
    {
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(opponent);

        var harm = new Harm();
        var attackers = opponent.Zones.Battlefield.GetCards().Creatures().Where(creature => CanAttackSeat(creature, self));
        var boosted = AttackerPumpForecast.For(opponent)?.Project([.. attackers]);
        foreach (var creature in attackers)
        {
            var dealt = AttackerPumpForecast.UnblockedDamage(creature, boosted);
            if (dealt <= 0) continue;
            harm += HarmOf(creature, dealt) + new Harm(BotPolicies.RingChoices.OpenHitLifeLoss(creature, self, dealt), 0);
            if (CommanderKills(self, creature, dealt)) return true;
        }

        return harm.Kills(self);
    }

    /// <summary>CR 508.1c. A public combat forecast after untapping uses the declaration's restrictions. By default it is
    /// for the attacker's next turn, so a restriction that ends before then doesn't count.</summary>
    public static bool CanAttackSeat(Permanent attacker, Player defender, bool afterCleanup = true)
    {
        var effects = attacker.ActiveEffects;
        return attacker.IsPresentOnBattlefield && attacker.IsEffectivelyCreature()
            && !BlockLegality.DefenderStopsAttack(attacker, effects)
            && (afterCleanup ? effects?.CannotAttackNextTurn(attacker) != true : !CombatDeclarationRules.ForbiddenToAttack(attacker, effects))
            && effects?.ForbiddenAttack(attacker, defender, afterCleanup) is null;
    }

    /// <summary>CR 704.6c — whether <paramref name="through"/> more combat damage from
    /// <paramref name="attacker"/>, a commander, is lethal to <paramref name="player"/>.</summary>
    public static bool CommanderKills(Player player, Permanent attacker, int through) =>
        through > 0
        && player.Game?.Commanders is { } commanders
        && commanders.Of(attacker) is { } commander
        && commanders.CombatDamageDealt(commander.Card, player.Id) + through >= CommanderState.LethalCombatDamage;

    /// <summary>The combat damage <paramref name="attacker"/> deals unblocked
    /// (CR 702.4b: twice with double strike).</summary>
    public static int AttackDamage(Permanent attacker) => CombatDamageAssignment.EstimateUnblockedDamage(attacker);

    /// <summary>
    /// What <paramref name="through"/> of <paramref name="attacker"/>'s combat
    /// damage does to the player it reaches, read as the engine deals it:
    /// poison counters instead of life with infect (CR 702.90b), and its total
    /// toxic value on top each time it deals damage (CR 702.164c). A double
    /// striker deals it twice when more than one strike's assignment gets through.
    /// </summary>
    public static Harm HarmOf(Permanent attacker, int through, bool singleHit = false)
    {
        if (through <= 0) return default;
        var asPoison = CombatAbilities.DealsPlayerDamageAsPoison(attacker);
        var hits = !singleHit && CombatAbilities.HasDoubleStrike(attacker) && through > attacker.CombatDamagePower() ? 2 : 1;
        var toxic = CombatAbilities.GetToxic(attacker) * hits;
        return asPoison ? new Harm(0, through + toxic) : new Harm(through, toxic);
    }

    /// <summary>The most combat damage one of <paramref name="opponent"/>'s
    /// commanders has dealt to <paramref name="self"/> (CR 903.10a counts each
    /// commander on its own).</summary>
    private static int CommanderDamageFrom(Player opponent, Player self)
    {
        if (self.Game?.Commanders is not { } commanders) return 0;
        var most = 0;
        foreach (var commander in commanders.Of(opponent))
        {
            most = Math.Max(most, commanders.CombatDamageDealt(commander.Card, self.Id));
        }
        return most;
    }

    /// <summary>The players other than <paramref name="self"/> still in the
    /// game (CR 800.4a), in turn order from <paramref name="self"/>.</summary>
    public static IEnumerable<Player> Others(GameContext ctx, Player self)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(self);
        return ApnapOrdering.Players(ctx.AllPlayers, self).Where(p => !ReferenceEquals(p, self) && !p.HasLost);
    }

    /// <summary>The opponents of <paramref name="self"/> still in the game, the
    /// biggest threat first.</summary>
    public static IReadOnlyList<Rating> Rank(GameContext ctx, Player self) =>
        Others(ctx, self)
            .Select(p => new Rating(p, Score(self, p)))
            .OrderByDescending(r => r.Score) // stable: turn order breaks a tie
            .ToList();

    /// <summary>
    /// The opponent a decision is weighed against: the biggest threat still in
    /// the game. With one other player it is that player, in the game or not
    /// (a finished game is still evaluated). Null when there is no one else.
    /// </summary>
    public static Player? Top(GameContext ctx, Player self)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(self);

        var seated = ctx.AllPlayers.Where(p => !ReferenceEquals(p, self)).ToList();
        if (seated.Count == 1) return seated[0];

        var ranked = Rank(ctx, self);
        return ranked.Count > 0 ? ranked[0].Opponent : null;
    }

    /// <summary>
    /// Each opponent's score as a share of the biggest one, in (0, 1]: how much
    /// something done to that opponent is worth beside the same done to the top
    /// threat. One for a lone opponent.
    /// </summary>
    public static IReadOnlyDictionary<Player, double> Weights(GameContext ctx, Player self)
    {
        var ranked = Rank(ctx, self);
        var weights = new Dictionary<Player, double>(ReferenceEqualityComparer.Instance);
        if (ranked.Count == 0) return weights;
        var top = ranked[0].Score;
        foreach (var (opponent, score) in ranked) weights[opponent] = score / top;
        return weights;
    }

    /// <summary>
    /// For a help the bot must give to someone: how much it is worth on another player's creature that attacks
    /// a third (CR 506.2), the more the bigger a threat the player attacked is. Below what the bot's own
    /// creature scores (above zero) and above a creature that only helps its owner (-1 or less). Null otherwise.
    /// <paramref name="weights"/> is <see cref="Weights"/>, read once for a whole list of candidates.
    /// </summary>
    public static double? LentToAnAttack(GameContext ctx, Player self, object candidate, Lazy<IReadOnlyDictionary<Player, double>> weights) =>
        candidate is Permanent attacker && !ReferenceEquals(attacker.Controller, self)
        && ctx.Combat?.DefendingPlayerOf(attacker) is { } defender && !ReferenceEquals(defender, self)
        && weights.Value.TryGetValue(defender, out var weight)
            ? (weight / 2) - 1
            : null;

    /// <summary>Whether the game has more than two seats, where choosing an
    /// opponent is a decision. Stays true when players have left.</summary>
    public static bool IsTable(GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.AllPlayers.Count > 2;
    }

    /// <summary>Choose one of the offered players from the printed effect and public board.</summary>
    public static Player? PickPlayer(Player chooser, IReadOnlyList<Player> candidates, BotIntent intent)
    {
        Player? best = null;
        var highest = double.NegativeInfinity;
        foreach (var candidate in candidates)
        {
            if (candidate == chooser && intent.HasAny(BotIntent.BenefitsTarget)) return candidate;
            var score = candidate == chooser ? 0 : Score(chooser, candidate);
            if (score <= highest) continue;
            best = candidate;
            highest = score;
        }
        return best;
    }

    /// <summary>
    /// A choice among players at a table of three or more ("choose an
    /// opponent", "choose a player"): the bot itself for something that helps
    /// the player chosen, otherwise the biggest threats first. False (not this
    /// policy's question) for any other choice and in a two-player game.
    /// </summary>
    public static bool TryChoosePlayers(GameContext? ctx, ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        answer = Array.Empty<object>();
        if (ctx is null || !IsTable(ctx) || request.Kind == ChoiceKind.YesNo) return false;
        var candidates = request.Candidates;
        if (candidates is not { Count: > 0 } || !candidates.All(c => c is Player)) return false;

        var self = ctx.Self;
        var helps = request.Intent.HasAny(
            BotIntent.Buff | BotIntent.Heal | BotIntent.Protection | BotIntent.Draw | BotIntent.Cantrip);
        var order = Rank(ctx, self).Select(r => (object)r.Opponent).ToList();
        order.Insert(helps ? 0 : order.Count, self);

        answer = order.Where(candidates.Contains)
            .Take(Math.Max(1, request.Min))
            .ToList();
        return answer.Count > 0;
    }
}
