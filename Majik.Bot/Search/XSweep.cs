using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Bot.Search;

/// <summary>
/// The bot's choice of X for an effect that takes a group off the battlefield, the group or its size being X
/// (CR 107.3): a destroy or a return to hand bounded by mana value X, X damage to each (CR 120.3, 704.5g) and
/// -X/-X to each (CR 704.5f). Read from the effect's definition, so a card is judged by what it says.
///
/// Each X the bot could pay is judged by what it takes: what the opponents lose, less what the bot gives up
/// (<see cref="SacrificeTradePolicy"/>, the measure of <see cref="GroupRemovalPolicy"/>). The X is the smallest
/// with the best result; when none is better than nothing there is no X, and the card stays in hand. Damage to
/// each player counts only where it ends a game: the smallest X that kills an opponent, and never one that
/// kills the bot without winning.
/// </summary>
internal static class XSweep
{
    /// <summary>What a player dying to the damage is worth, above any board.</summary>
    private const int Kill = 10_000;

    /// <summary>Whether <paramref name="effect"/> takes a group that X sizes.</summary>
    public static bool SizedByX(EffectDef? effect) => effect switch
    {
        EffectDef.Destroy { Who: Affected.Each each } => BoundedByX(each),
        EffectDef.ReturnToOwnersHand { Who: Affected.Each each } => BoundedByX(each),
        EffectDef.DealDamage { Recipient: Affected.Each } damage => damage.Amount == QuantityDef.AnnouncedX,
        EffectDef.ModifyPt { Who: Affected.Each, Toughness: QuantityDef.Negated { Inner: var inner } } =>
            inner == QuantityDef.AnnouncedX,
        _ => false,
    };

    /// <summary>The X to announce among 0 to <paramref name="largest"/>; null when no X is worth the card.</summary>
    /// <param name="source">A permanent the activation gives up as a cost, or null.</param>
    public static int? Choose(GameContext ctx, Player self, EffectDef effect, int largest,
        Func<int, bool> allowed, Permanent? source = null)
    {
        int? best = null;
        var bestWorth = 0;
        for (var x = 0; x <= largest; x++)
        {
            if (!allowed(x)) continue;
            if (Worth(ctx, self, effect, x, source) is { } worth && worth > bestWorth) (best, bestWorth) = (x, worth);
        }
        return best;
    }

    /// <summary>What announcing <paramref name="x"/> gains; null when it loses the bot the game.</summary>
    public static int? Worth(GameContext ctx, Player self, EffectDef effect, int x, Permanent? source = null)
    {
        var theirs = 0;
        var mine = 0;
        var sourceTaken = false;
        foreach (var player in ctx.AllPlayers)
        {
            foreach (var card in player.Zones.Battlefield.GetCards())
            {
                if (card is not Permanent permanent || !Takes(effect, self, permanent, x)) continue;
                if (ReferenceEquals(permanent.Controller, self)) mine += SacrificeTradePolicy.GiveUpValue(permanent);
                else theirs += SacrificeTradePolicy.Value(permanent);
                sourceTaken |= ReferenceEquals(permanent, source);
            }
        }
        if (source is not null && !sourceTaken) mine += SacrificeTradePolicy.GiveUpValue(source);

        if (effect is EffectDef.DealDamage { Players: var players } && players != DamagedPlayers.None)
        {
            var opponents = ctx.AllPlayers.Where(p => !ReferenceEquals(p, self) && !p.HasLost).ToList();
            var killed = opponents.Count(p => x >= p.LifeTotal);
            if (players == DamagedPlayers.Each && x >= self.LifeTotal && killed < opponents.Count) return null;
            theirs += killed * Kill;
        }
        return theirs - mine;
    }

    private static bool BoundedByX(Affected.Each each) =>
        each.ManaValue is { AtLeast: false } bound && bound.Value == QuantityDef.AnnouncedX;

    private static bool Takes(EffectDef effect, Player self, Permanent permanent, int x)
    {
        switch (effect)
        {
            case EffectDef.Destroy { Who: Affected.Each each }:
                return each.Includes(permanent, self) && permanent.GetEffectiveManaValue() <= x
                    && !CombatAbilities.HasIndestructible(permanent);
            case EffectDef.ReturnToOwnersHand { Who: Affected.Each each }:
                return each.Includes(permanent, self) && permanent.GetEffectiveManaValue() <= x;
            case EffectDef.DealDamage { Recipient: Affected.Each each }:
                if (x <= 0 || !each.Includes(permanent, self)) return false;
                if (permanent is Creature damaged)
                    return x >= damaged.Toughness - damaged.Damage && !CombatAbilities.HasIndestructible(permanent);
                return permanent.GetEffectiveLoyalty() is { } loyalty && x >= loyalty;
            case EffectDef.ModifyPt { Who: Affected.Each each }:
                return permanent is Creature shrunk && each.Includes(permanent, self) && x >= shrunk.Toughness;
            default:
                return false;
        }
    }
}
