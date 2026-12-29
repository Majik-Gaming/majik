using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>Projects the public changes of an independent sequence in order (CR 608.2c, 704.3).</summary>
internal ref struct SequenceWorth(GameContext game, ICard? source, object? target, Func<Permanent, bool>? givesUp)
{
    internal static bool Supports(EffectDef.Instructions joined) => Supports(joined, out _);

    internal static bool Supports(EffectDef.Instructions joined, out bool createsPredefinedTokens)
    {
        createsPredefinedTokens = false;
        if (joined.Steps.Count is < 2 or > 3) return false;
        var targets = 0;
        for (var index = 0; index < joined.Steps.Count; index++)
        {
            var step = joined.Steps[index];
            if (!Supports(step) || Targets(step) && ++targets > 1) return false;
            createsPredefinedTokens |= step is EffectDef.CreatePredefinedTokens;
        }
        return true;
    }

    private static bool Targets(EffectDef step) => step is
        EffectDef.PlayersDraw { Who: Drawers.Target } or EffectDef.LoseLife { Who: LifeLosers.Target }
        or EffectDef.PutCounters { Who: Affected.Target } or EffectDef.DealDamage { Recipient: Affected.Target }
        or EffectDef.Destroy { Who: Affected.Target } or EffectDef.CreatePredefinedTokens { Creator: not null };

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

    private readonly Player _you = game.Self;
    private int _hand = game.Self.Zones.Hand.Count;
    private int _library = game.Self.Zones.Library.Count;
    private int _life = game.Self.LifeTotal;
    private int _worth;
    private bool _failed;
    private Dictionary<Player, int>? _otherLife;
    private Func<DamageIntent, DamageIntent?>? _damagePreview;

    internal static int Of(EffectDef.Instructions joined, GameContext game, ICard? source, object? target,
        Func<Permanent, bool>? givesUp = null)
    {
        var projection = new SequenceWorth(game, source, target, givesUp);
        foreach (var step in joined.Steps)
        {
            step.ProjectSequenceWorth(ref projection);
            if (projection._failed) return int.MinValue;
        }
        return projection._life <= 0 || projection._library == 0 && projection._library < game.Self.Zones.Library.Count
            ? int.MinValue : projection._worth;
    }

    internal void Add(EffectDef.Draw step)
    {
        if (step.Count is QuantityDef.Fixed draw) Draw(draw.Value);
    }

    internal void Add(EffectDef.Discard step)
    {
        var cards = Math.Min(_hand, step.Count);
        _hand -= cards;
        _worth -= CreatureSacrificeActivationPolicy.PointsPerCard * cards;
    }

    internal void Add(EffectDef.GainLife step)
    {
        if (step.Amount is not QuantityDef.Fixed gain) return;
        var gained = _you.PreviewLifeGain(gain.Value);
        _life += gained;
        _worth += gained;
    }

    internal void Add(EffectDef.LoseLife step)
    {
        if (step.Amount is not QuantityDef.Fixed loss) return;
        if (step.Who == LifeLosers.You)
            LoseLife(_you, loss.Value);
        else if (step.Who == LifeLosers.EachOpponent)
        {
            foreach (var opponent in ContextOpponents.Of(game.AllPlayers, _you)) LoseLife(opponent, loss.Value);
        }
        else if (target is Player recipient)
            LoseLife(recipient, loss.Value);
    }

    internal void Add(EffectDef.DealDamage step)
    {
        if (step.Amount is not QuantityDef.Fixed damage) return;
        if (source is not null)
            _damagePreview ??= _you.Game?.Services.Replacements.PreviewDamageSequence(greatest: false);
        if (step.Players == DamagedPlayers.You)
            Damage(_you, damage.Value);
        else if (step.Players == DamagedPlayers.Opponents)
        {
            foreach (var opponent in ContextOpponents.Of(game.AllPlayers, _you)) Damage(opponent, damage.Value);
        }
        else if (step.Recipient is Affected.Target && target is Player or Permanent)
            Damage(target, damage.Value);
    }

    internal void Add(EffectDef.PlayersDraw step)
    {
        if (step.Count is not QuantityDef.Fixed draw || target is not Player player) return;
        if (player == _you)
            Draw(draw.Value);
        else if (ContextOpponents.AreOpposed(_you, player))
        {
            var theirs = PairedDrawPolicy.Expected(player, draw.Value);
            _worth += theirs > player.Zones.Library.Count ? SacrificeGain.Win : -theirs;
        }
    }

    internal void Add(EffectDef.PutCounters step)
    {
        if ((step.Who is Affected.ThisObject ? source : target) is Permanent { IsPresentOnBattlefield: true } permanent
            && (step.Who is not Affected.ThisObject || givesUp?.Invoke(permanent) != true))
            _worth += CounterPlacementWorth.Project(permanent, _you, step);
    }

    internal void Add(EffectDef.CreatePredefinedTokens step)
    {
        if (step.Count is not QuantityDef.Fixed tokens) return;
        if (step.Creator is null || target is Player player && player == _you)
            _worth += PredefinedTokensWorth.Of(step.Token, tokens.Value, _library, givesUp);
        else if (target is Player recipient && ContextOpponents.AreOpposed(_you, recipient))
            _worth -= PredefinedTokensWorth.Of(step.Token, tokens.Value, recipient.Zones.Library.Count, null);
    }

    internal void Add(EffectDef.CreateCreatureTokens step)
    {
        if (step.Count is QuantityDef.Fixed tokens) _worth += CreatureSacrificeActivationPolicy.PointsPerCard * tokens.Value;
    }

    internal void Add(EffectDef.LibraryLook step)
    {
        if (step.Count is QuantityDef.Fixed look && (step.Operation != LibraryOperation.Surveil || _library > look.Value))
            _worth += Math.Min(look.Value, _library);
    }

    internal void Add(EffectDef.Destroy step)
    {
        if (step.Who is not Affected.Target || target is not Permanent { IsPresentOnBattlefield: true } victim
            || victim.HasEffectiveKeyword("Indestructible")) return;
        var value = SacrificeTradePolicy.Value(victim);
        _worth += victim.Controller == _you ? -value : value;
    }

    private void Draw(int count)
    {
        var draws = PairedDrawPolicy.Expected(_you, count, _you.Zones.Library.Count - _library);
        if (draws > _library)
        {
            _failed = true;
            return;
        }
        _library -= draws;
        _hand += draws;
        _worth += CreatureSacrificeActivationPolicy.PointsPerCard * draws;
    }

    private void LoseLife(Player recipient, int amount)
    {
        if (amount <= 0 || recipient.HasLost || recipient.Replacements?.Prohibits(new LifeLossIntent(recipient, amount)) == true)
            return;
        if (recipient == _you)
        {
            _life -= amount;
            _worth -= amount;
            return;
        }
        _otherLife ??= [];
        var before = _otherLife.GetValueOrDefault(recipient, recipient.LifeTotal);
        _otherLife[recipient] = before - amount;
        _worth += !ContextOpponents.AreOpposed(_you, recipient) ? -amount
            : before > 0 && amount >= before ? SacrificeGain.Win : amount;
    }

    private void Damage(object recipient, int amount)
    {
        if (source is not null && _damagePreview is not null)
        {
            var intent = recipient switch
            {
                Player player => new DamageIntent(source, amount, TargetPlayer: player),
                Permanent creature when creature.IsEffectivelyCreature() =>
                    new DamageIntent(source, amount, TargetCreature: creature),
                _ => new DamageIntent(source, amount, TargetPlaneswalker: (Permanent)recipient),
            };
            if (_damagePreview(intent) is not { Amount: > 0, Target: { } chosen } kept) return;
            recipient = chosen;
            amount = kept.Amount;
        }
        if (recipient is Player seat) LoseLife(seat, amount);
        else if (recipient is Permanent { IsPresentOnBattlefield: true } permanent && amount > 0
            && TargetedDamageActivationPolicy.Fells(permanent, amount,
                source is Permanent dealer && CombatAbilities.HasDeathtouch(dealer)))
        {
            var value = SacrificeTradePolicy.Value(permanent);
            _worth += ContextOpponents.AreOpposed(_you, permanent.Controller) ? value : -value;
        }
    }
}
