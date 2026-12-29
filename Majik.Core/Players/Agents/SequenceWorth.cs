using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>Projects the public changes of an independent sequence in order (CR 608.2c, 704.3).</summary>
internal static class SequenceWorth
{
    internal static bool Supports(EffectDef.Instructions joined)
    {
        if (joined.Steps.Count is < 2 or > 3) return false;
        var targets = 0;
        foreach (var step in joined.Steps)
            if (!Supports(step) || Targets(step) && ++targets > 1) return false;
        return true;
    }

    private static bool Targets(EffectDef step) => step is
        EffectDef.PlayersDraw { Who: Drawers.Target } or EffectDef.LoseLife { Who: LifeLosers.Target }
        or EffectDef.PutCounters { Who: Affected.Target } or EffectDef.DealDamage { Recipient: Affected.Target }
        or EffectDef.Destroy { Who: Affected.Target };

    private static bool Supports(EffectDef step) => step is EffectDef.Draw { Count: QuantityDef.Fixed }
        or EffectDef.PlayersDraw { Who: Drawers.Target, Count: QuantityDef.Fixed }
        or EffectDef.Discard or EffectDef.GainLife { Amount: QuantityDef.Fixed }
        or EffectDef.LoseLife { Amount: QuantityDef.Fixed, Who: not LifeLosers.ThatPlayer }
        or EffectDef.PutCounters { Who: Affected.ThisObject or Affected.Target }
        or EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed }
        or EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed }
        or EffectDef.DealDamage { Amount: QuantityDef.Fixed, Dealer: null, Recipient: Affected.Target, Players: DamagedPlayers.None }
        or EffectDef.DealDamage { Amount: QuantityDef.Fixed, Dealer: null, Recipient: null, Players: DamagedPlayers.You or DamagedPlayers.Opponents }
        or EffectDef.LibraryLook { Count: QuantityDef.Fixed }
        or EffectDef.Destroy { Who: Affected.Target };

    internal static int Of(EffectDef.Instructions joined, GameContext game, ICard? source, object? target,
        Func<Permanent, bool>? givesUp = null)
    {
        var you = game.Self;
        var hand = you.Zones.Hand.Count;
        var library = you.Zones.Library.Count;
        var life = you.LifeTotal;
        var worth = 0;
        Dictionary<Player, int>? otherLife = null;
        Func<DamageIntent, DamageIntent?>? damagePreview = null;
        foreach (var step in joined.Steps)
        {
            switch (step)
            {
                case EffectDef.Draw { Count: QuantityDef.Fixed draw }:
                    if (!Draw(draw.Value)) return int.MinValue;
                    break;
                case EffectDef.Discard discard:
                    var cards = Math.Min(hand, discard.Count);
                    hand -= cards;
                    worth -= CreatureSacrificeActivationPolicy.PointsPerCard * cards;
                    break;
                case EffectDef.GainLife { Amount: QuantityDef.Fixed gain }:
                    var gained = you.PreviewLifeGain(gain.Value);
                    life += gained;
                    worth += gained;
                    break;
                case EffectDef.LoseLife { Amount: QuantityDef.Fixed loss } loses:
                    if (loses.Who == LifeLosers.You)
                        LoseLife(you, loss.Value);
                    else if (loses.Who == LifeLosers.EachOpponent)
                    {
                        foreach (var opponent in game.AllPlayers)
                            if (ContextOpponents.AreOpposed(you, opponent)) LoseLife(opponent, loss.Value);
                    }
                    else if (target is Player recipient)
                        LoseLife(recipient, loss.Value);
                    break;
                case EffectDef.DealDamage { Amount: QuantityDef.Fixed damage } dealt:
                    if (source is not null)
                        damagePreview ??= you.Game?.Services.Replacements.PreviewDamageSequence(greatest: false);
                    if (dealt.Players == DamagedPlayers.You)
                        Damage(you, damage.Value);
                    else if (dealt.Players == DamagedPlayers.Opponents)
                    {
                        foreach (var opponent in game.AllPlayers)
                            if (!opponent.HasLost && ContextOpponents.AreOpposed(you, opponent))
                                Damage(opponent, damage.Value);
                    }
                    else if (dealt.Recipient is Affected.Target && target is Player player)
                        Damage(player, damage.Value);
                    else if (dealt.Recipient is Affected.Target && target is Permanent hit)
                        Damage(hit, damage.Value);
                    break;
                case EffectDef.PlayersDraw { Count: QuantityDef.Fixed draw } when target is Player player:
                    if (player == you)
                    {
                        if (!Draw(draw.Value)) return int.MinValue;
                    }
                    else if (ContextOpponents.AreOpposed(you, player))
                    {
                        var theirs = PairedDrawPolicy.Expected(player, draw.Value);
                        worth += theirs > player.Zones.Library.Count ? SacrificeGain.Win : -theirs;
                    }
                    break;
                case EffectDef.PutCounters put when (put.Who is Affected.ThisObject ? source : target) is Permanent permanent
                    && permanent.IsPresentOnBattlefield && (put.Who is not Affected.ThisObject || givesUp?.Invoke(permanent) != true):
                    worth += CounterPlacementWorth.Project(permanent, you, put);
                    break;
                case EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed tokens }:
                    worth += tokens.Value;
                    break;
                case EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed tokens }:
                    worth += CreatureSacrificeActivationPolicy.PointsPerCard * tokens.Value;
                    break;
                case EffectDef.LibraryLook { Count: QuantityDef.Fixed look } instruction:
                    var seen = Math.Min(look.Value, library);
                    if (instruction.Operation == LibraryOperation.Surveil && library <= look.Value) break;
                    worth += seen;
                    break;
                case EffectDef.Destroy when target is Permanent victim && victim.IsPresentOnBattlefield
                    && !victim.HasEffectiveKeyword("Indestructible"):
                    var value = SacrificeTradePolicy.Value(victim);
                    worth += victim.Controller == you ? -value : value;
                    break;
            }
        }
        return life <= 0 || library == 0 && library < you.Zones.Library.Count ? int.MinValue : worth;

        bool Draw(int count)
        {
            var draws = PairedDrawPolicy.Expected(you, count, you.Zones.Library.Count - library);
            if (draws > library) return false;
            library -= draws;
            hand += draws;
            worth += CreatureSacrificeActivationPolicy.PointsPerCard * draws;
            return true;
        }

        void LoseLife(Player recipient, int amount)
        {
            if (amount <= 0 || recipient.HasLost || recipient.Replacements?.Prohibits(new LifeLossIntent(recipient, amount)) == true)
                return;
            if (recipient == you)
            {
                life -= amount;
                worth -= amount;
                return;
            }
            otherLife ??= [];
            var before = otherLife.GetValueOrDefault(recipient, recipient.LifeTotal);
            otherLife[recipient] = before - amount;
            worth += !ContextOpponents.AreOpposed(you, recipient) ? -amount
                : before > 0 && amount >= before ? SacrificeGain.Win : amount;
        }

        void Damage(object recipient, int amount)
        {
            if (source is not null && damagePreview is not null)
            {
                var intent = recipient switch
                {
                    Player player => new DamageIntent(source, amount, TargetPlayer: player),
                    Permanent creature when creature.IsEffectivelyCreature() =>
                        new DamageIntent(source, amount, TargetCreature: creature),
                    _ => new DamageIntent(source, amount, TargetPlaneswalker: (Permanent)recipient),
                };
                if (damagePreview(intent) is not { Amount: > 0, Target: { } chosen } kept) return;
                recipient = chosen;
                amount = kept.Amount;
            }
            if (recipient is Player seat) LoseLife(seat, amount);
            else if (recipient is Permanent { IsPresentOnBattlefield: true } permanent && amount > 0
                && TargetedDamageActivationPolicy.Fells(permanent, amount,
                    source is Permanent dealer && CombatAbilities.HasDeathtouch(dealer)))
            {
                var value = SacrificeTradePolicy.Value(permanent);
                worth += ContextOpponents.AreOpposed(you, permanent.Controller) ? value : -value;
            }
        }
    }
}
