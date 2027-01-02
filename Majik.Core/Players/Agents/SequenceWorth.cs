using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Projects the public changes of an independent sequence in order (CR 608.2c, 704.3).</summary>
internal ref struct SequenceWorth(GameContext game, ICard? source, object? target, Func<Permanent, bool>? givesUp)
{
    internal static EffectDef.Instructions? BoundPart(EffectDef.Instructions joined) =>
        OrderedSteps.HasPermanentRider(joined) || UntapShield(joined) is not null ? joined
        : joined is { Joins: [EffectDef.StepJoin.Paragraph], Steps: [EffectDef.Instructions first, _] }
            && OrderedSteps.HasPermanentRider(first) ? first : null;

    // CR 601.2c, 608.2c: both tap and stun act on the same announced group, before the independent payoff.
    internal static bool TapParagraph(EffectDef effect, out EffectDef tap, out EffectDef payoff)
    {
        if (effect is EffectDef.Instructions { Joins: [EffectDef.StepJoin.Paragraph], Steps: [var first, var last] }
            && (first is EffectDef.Tap { Who: Affected.Target { Slot: 0 } }
                || first is EffectDef.Instructions { Steps: [EffectDef.Tap { Who: Affected.Target { Slot: 0 } },
                    EffectDef.PutCounters { Who: Affected.Target { Slot: 0 }, Counter: var counter }] }
                    && counter == Counters.CounterType.Stun)
            && last is EffectDef.Draw { Count: QuantityDef.Fixed })
        {
            (tap, payoff) = (first, last);
            return true;
        }
        (tap, payoff) = (null!, null!);
        return false;
    }

    internal static int TapValue(EffectDef tap, GameContext game, Permanent permanent) =>
        tap is EffectDef.Instructions joined ? BoundStepWorth.For(joined, game, permanent, source: false)
            : BoundStepWorth.ForStep(tap, game, permanent);

    internal static bool Supports(EffectDef.Instructions joined) => Supports(joined, out _);

    internal static bool Supports(EffectDef.Instructions joined, out bool createsPredefinedTokens)
    {
        createsPredefinedTokens = false;
        if (joined.IsLifeLostRider()) return true;
        if (UntapShield(joined) is not null) return true;
        if (joined.Steps.Count < 2 || joined.Steps.Count > 3 && !joined.HasNamedDiscard) return false;
        var bound = BoundPart(joined);
        var hasTarget = false;
        int? targetSlot = null;
        for (var index = 0; index < joined.Steps.Count; index++)
        {
            var step = joined.Steps[index];
            if (ReferenceEquals(step, bound) && Supports(bound!)
                || ReferenceEquals(joined, bound) && OrderedSteps.ChangedPermanent(step) is Affected.Target or Affected.ThisObject)
                continue;
            if (!Supports(step) && !(index == 0 && step is { IsVariableTokenBatch: true, HasInstructionValue: true }))
                return false;
            if (Targets(step))
            {
                var slot = JoinedTargets.Slot(step);
                if (hasTarget && (slot is null || slot != targetSlot)) return false;
                hasTarget = true;
                targetSlot = slot;
            }
            createsPredefinedTokens |= step is EffectDef.CreatePredefinedTokens;
        }
        return true;
    }

    internal static EffectDef.PreventAllDamageThisTurn? UntapShield(EffectDef.Instructions joined) =>
        joined.Steps is [EffectDef.Untap { Who: Affected.Target { Slot: 0 } }, EffectDef.PreventAllDamageThisTurn shield]
            && (shield.Damage.To is { Kind: DamageEndpointKind.Target, Slot: 0 }
                || shield.Damage.From is { Kind: DamageEndpointKind.Target, Slot: 0 })
            ? shield : null;

    private static bool Targets(EffectDef step) => step is
        EffectDef.PlayersDraw { Who: Drawers.Target } or EffectDef.GainLife { Who: Drawers.Target }
        or EffectDef.PlayersDiscard { Who: Drawers.Target }
        or EffectDef.Mill { Who: Drawers.Target }
        or EffectDef.LoseLife { Who: LifeLosers.Target } or EffectDef.PlayerSacrifices { Who: Drawers.Target }
        or EffectDef.PutCounters { Who: Affected.Target } or EffectDef.DealDamage { Recipient: Affected.Target }
        or EffectDef.Destroy { Who: Affected.Target } or EffectDef.CreatePredefinedTokens { Creator: not null }
        || JoinedTargetWorth.SupportsStep(step) && JoinedTargets.Slot(step) is not null;

    private static bool Supports(EffectDef step) => step is EffectDef.Draw { Count: QuantityDef.Fixed }
        or EffectDef.PlayersDraw { Who: Drawers.Target, Count: QuantityDef.Fixed }
        or EffectDef.PlayersDraw { Who: Drawers.Each, Count: QuantityDef.Fixed, MayDraw: false }
        or EffectDef.Discard or EffectDef.SkipTurns
        or EffectDef.PlayersDiscard { UnlessKind: null, Who: Drawers.Target or Drawers.You or Drawers.Each or Drawers.EachOtherPlayer }
        or EffectDef.Mill { Who: Drawers.Target or Drawers.You or Drawers.Each, Count: QuantityDef.Fixed }
        or EffectDef.PlayerSacrifices { Count: null or QuantityDef.Fixed, Who: Drawers.Each or Drawers.EachOtherPlayer or Drawers.Target }
        or EffectDef.GainLife { Amount: QuantityDef.Fixed, Who: null or Drawers.You or Drawers.Target or Drawers.Each }
        or EffectDef.LoseLife { Amount: QuantityDef.Fixed, Who: not LifeLosers.ThatPlayer }
        or EffectDef.PutCounters { Who: Affected.ThisObject or Affected.Target }
        or EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed }
        or EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed }
        or EffectDef.DealDamage { Amount: QuantityDef.Fixed, Dealer: null, Recipient: Affected.Target, Players: DamagedPlayers.None }
        or EffectDef.DealDamage { Amount: QuantityDef.Fixed, Dealer: null, Recipient: null, Players: DamagedPlayers.You or DamagedPlayers.Opponents }
        or EffectDef.LibraryLook { Count: QuantityDef.Fixed }
        or EffectDef.KeywordAction { Action: KeywordActionKind.Proliferate or KeywordActionKind.Incubate }
        or EffectDef.Exile { Who: Affected.AttachedHost, UntilSourceLeaves: null }
        or EffectDef.Destroy { Who: Affected.Target } || JoinedTargetWorth.SupportsStep(step);

    private readonly Player _you = game.Self;
    private int _hand = game.Self.Zones.Hand.Count;
    private int _library = game.Self.Zones.Library.Count;
    private int _life = game.Self.LifeTotal;
    private int _worth;
    private bool _failed;
    private bool _everyoneLoses;
    private Dictionary<Player, int>? _otherLife;
    private Dictionary<Player, int>? _otherHands;
    private Dictionary<Player, int>? _otherLibraries;
    private Func<DamageIntent, DamageIntent?>? _damagePreview;

    internal static int Of(EffectDef.Instructions joined, GameContext game, ICard? source, object? target,
        Func<Permanent, bool>? givesUp = null)
    {
        if (joined.IsLifeLostRider()) return source is null ? 0 : joined.LifeLostRiderWorth(game, source);
        if (UntapShield(joined) is { } shield)
        {
            if (target is not Permanent creature || TurnDamageWorth.Waiting(game)) return 0;
            var prevention = TurnDamageWorth.For(game, shield, source, target, givesUp);
            return prevention < 0 ? prevention : prevention + UntapWorth.For(game, creature, [], givesUp);
        }
        var projection = new SequenceWorth(game, source, target, givesUp);
        if (joined.HasNamedDiscard)
        {
            if (target is Player) projection._otherHands = [];
            if (source is { Zone: ZoneType.Hand } && projection._you.Zones.Hand.CardsView.Contains(source))
                projection._hand--;
        }
        var bound = BoundPart(joined);
        if (bound is not null)
        {
            if (target is Permanent recipient) projection._worth += BoundStepWorth.For(bound, game, recipient, source: false);
            if (source is Permanent permanent && givesUp?.Invoke(permanent) != true)
                projection._worth += BoundStepWorth.For(bound, game, permanent, source: true, sacrifice: givesUp is not null);
        }
        foreach (var step in joined.Steps)
        {
            if (ReferenceEquals(step, bound)
                || ReferenceEquals(joined, bound) && OrderedSteps.ChangedPermanent(step) is Affected.Target or Affected.ThisObject)
                continue;
            projection.Project(step, target);
            if (projection._failed) return int.MinValue;
        }
        var worth = projection.UntargetedWorth(game);
        return worth > int.MinValue && ReferenceEquals(target, game.Self) && CanImproveHand(joined, game.Self)
            ? worth + 1 : worth;
    }

    // The draw and voluntary choice of which cards to discard can trade a surplus card for a new one (CR 608.2c).
    private static bool CanImproveHand(EffectDef.Instructions joined, Player player) => joined.Steps is
        [EffectDef.PlayersDraw { Who: Drawers.Target drawTarget, Count: QuantityDef.Fixed { Value: var draws } },
         EffectDef.PlayersDiscard { Who: Drawers.Target discardTarget, AtRandom: false, Amount: DiscardAmount.Fixed } discard]
        && drawTarget.Slot == discardTarget.Slot && draws == discard.Count
        && PairedDrawPolicy.Expected(player, draws) == draws
        && DiscardForDrawPolicy.Pick(player, player.Zones.Hand.CardsView) is not null;

    internal static int Untargeted(EffectDef.Instructions joined, GameContext game, ICard? source,
        Func<Permanent, bool>? givesUp)
    {
        if (joined.IsLifeLostRider()) return source is null ? 0 : joined.LifeLostRiderWorth(game, source);
        var projection = new SequenceWorth(game, source, null, givesUp);
        foreach (var step in joined.Steps)
            if (JoinedTargets.Slot(step) is null) projection.Project(step, null);
        return projection.UntargetedWorth(game);
    }

    internal static int Untargeted(EffectDef step, GameContext game, ICard source)
    {
        if (!Supports(step) || Targets(step)) return 0;
        var projection = new SequenceWorth(game, source, null, null);
        projection.Project(step, null);
        return projection.UntargetedWorth(game);
    }

    private int UntargetedWorth(GameContext game) => _failed || _life <= 0
        || _library == 0 && _library < game.Self.Zones.Library.Count ? int.MinValue : _worth + LifeWorth();

    private void Project(EffectDef step, object? selected)
    {
        if (JoinedTargetWorth.SupportsStep(step))
            _worth += JoinedTargetWorth.Project(step, game, source, selected, givesUp);
        else step.ProjectSequenceWorth(ref this);
    }

    // CR 704.3, 704.5a: life totals are judged once, after the last step. A loss for each player that ends below the bot's
    // own total is weighed as LifeLossWorth.ForEveryone weighs it alone: at low life only an opponent's end is worth it.
    private readonly int LifeWorth()
    {
        var own = _life - _you.LifeTotal;
        if (_otherLife is null) return own;
        var (others, finishes) = (0, false);
        foreach (var (player, life) in _otherLife)
        {
            var lost = player.LifeTotal - life;
            if (!ContextOpponents.AreOpposed(_you, player)) others -= lost;
            else if (OpponentThreat.TakesTheLastLife(player, lost))
            {
                finishes = true;
                others += SacrificeGain.Win;
            }
            else others += lost;
        }
        if (_everyoneLoses && own < 0 && !finishes && LifeLossRule.IsLow(_you)) others = Math.Min(others, 0);
        return own + others;
    }

    internal void Add(EffectDef.Draw step)
    {
        if (step.Count is QuantityDef.Fixed draw) Draw(draw.Value);
    }

    internal void Add(EffectDef.SkipTurns step) => _worth += SkipTurnWorth.Of(game, step.Count);

    internal void Add(EffectDef.Discard step)
    {
        var cards = Math.Min(_hand, step.Count);
        _hand -= cards;
        _worth -= CreatureSacrificeActivationPolicy.PointsPerCard * cards;
    }

    internal void Add(EffectDef.PlayersDiscard step)
    {
        var count = step.ForecastCount(_you, source);
        if (step.Who is Drawers.You) Discard(_you, count);
        else if (step.Who is Drawers.Target && target is Player player) Discard(player, count);
        else if (step.Who is Drawers.Each or Drawers.EachOtherPlayer)
            foreach (var seat in ApnapOrdering.Players(game))
                if (step.Who is Drawers.Each { Group: DamagedPlayers.Each }
                    || (step.Who is Drawers.EachOtherPlayer ? seat != _you : ContextOpponents.AreOpposed(_you, seat)))
                    Discard(seat, count);
    }

    private void Discard(Player player, int count)
    {
        if (player.HasLost || count == 0) return;
        var held = player == _you ? _hand : _otherHands?.GetValueOrDefault(player, player.Zones.Hand.Count) ?? player.Zones.Hand.Count;
        var discarded = Math.Min(held, count);
        if (player == _you) _hand -= discarded;
        else (_otherHands ??= [])[player] = held - discarded;

        _worth += ContextOpponents.AreOpposed(_you, player) ? DrawValue(discarded) : -DrawValue(discarded);
    }

    internal void Add(EffectDef.Mill step)
    {
        if (step.Count is not QuantityDef.Fixed { Value: > 0 } count) return;
        if (step.Who is Drawers.You)
            Mill(_you, count.Value);
        else if (step.Who is Drawers.Target && target is Player player)
            Mill(player, count.Value);
        else if (step.Who is Drawers.Each group)
            foreach (var seat in ApnapOrdering.Players(game))
                if (LifeGainRiderPolicy.Includes(group, _you, seat)) Mill(seat, count.Value);
    }

    private void Mill(Player player, int count)
    {
        if (player.HasLost) return;
        if (player == _you)
        {
            _library = Math.Max(0, _library - count);
            return;
        }
        var library = LibraryRemaining(player);
        if (library == 0) return;
        (_otherLibraries ??= [])[player] = Math.Max(0, library - count);
        // CR 704.5b: an empty library threatens a loss on the next draw.
        if (count >= library) _worth += MillWorth.For(_you, player, player.Zones.Library.Count);
    }

    private int LibraryRemaining(Player player) =>
        _otherLibraries?.GetValueOrDefault(player, player.Zones.Library.Count) ?? player.Zones.Library.Count;

    internal void Add(EffectDef.GainLife step)
    {
        if (step.Amount is not QuantityDef.Fixed gain) return;
        if (step.Who is null or Drawers.You)
            GainLife(_you, gain.Value);
        else if (step.Who is Drawers.Each group)
        {
            foreach (var player in ApnapOrdering.Players(game))
                if (LifeGainRiderPolicy.Includes(group, _you, player)) GainLife(player, gain.Value);
        }
        else if (step.Who is Drawers.Target && target is Player recipient)
            GainLife(recipient, gain.Value);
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
        else if (step.Who == LifeLosers.EachPlayer)
        {
            _everyoneLoses = true;
            foreach (var player in ApnapOrdering.Players(game)) LoseLife(player, loss.Value);
        }
        else if (step.Who == LifeLosers.Target && target is Player recipient)
            LoseLife(recipient, loss.Value);
    }

    internal void Add(EffectDef.PlayerSacrifices step)
    {
        if (step.Who is Drawers.Target)
        {
            if (target is Player victim) _worth += SacrificeWorth.Of(step, _you, [victim]);
        }
        else _worth += SacrificeWorth.Of(step, _you, SacrificeWorth.Named(step, game, _you));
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
        if (step.Count is not QuantityDef.Fixed draw) return;
        if (step.Who is Drawers.Target && target is Player player)
            DrawFor(player, draw.Value);
        else if (step.Who is Drawers.Each group)
        {
            _otherHands ??= [];
            foreach (var seat in ApnapOrdering.Players(game))
                if (LifeGainRiderPolicy.Includes(group, _you, seat)) DrawFor(seat, draw.Value);
        }
    }

    private void DrawFor(Player player, int count)
    {
        if (player.HasLost) return;
        if (player == _you)
        {
            Draw(count);
            return;
        }
        var opposed = ContextOpponents.AreOpposed(_you, player);
        if (!opposed && _otherHands is null) return;
        var library = LibraryRemaining(player);
        var draws = PairedDrawPolicy.Expected(player, count, player.Zones.Library.Count - library);
        if (draws > library)
        {
            var loss = player.Replacements?.SavesFromEmptyLibrary(player) == true ? -SacrificeGain.Win : SacrificeGain.Win;
            _worth += opposed ? loss : -loss;
        }
        else _worth += (opposed ? -1 : 1) * (_otherHands is null ? draws : DrawValue(draws));
        if (_otherHands is not null)
        {
            _otherHands[player] = _otherHands.GetValueOrDefault(player, player.Zones.Hand.Count) + Math.Min(draws, library);
            (_otherLibraries ??= [])[player] = Math.Max(0, library - draws);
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
        if (step.Count is not QuantityDef.Fixed tokens)
        {
            if (step.Creator is null && step.HasInstructionValue)
                _worth += PredefinedTokensWorth.Counted(step, _you, source, givesUp);
            return;
        }
        if (step.Creator is null || target is Player player && player == _you)
            _worth += PredefinedTokensWorth.Of(step.Token, tokens.Value, _library, givesUp);
        else if (target is Player recipient && ContextOpponents.AreOpposed(_you, recipient))
            _worth -= PredefinedTokensWorth.Of(step.Token, tokens.Value, recipient.Zones.Library.Count, null);
    }

    internal void Add(EffectDef.CreateCreatureTokens step)
    {
        if (step.Count is QuantityDef.Fixed tokens) _worth += CreatureSacrificeActivationPolicy.PointsPerCard * tokens.Value;
        else if (source is not null && step.HasInstructionValue) _worth += step.InstructionValue(game, source, givesUp);
    }

    internal void Add(EffectDef.LibraryLook step)
    {
        if (step.Count is QuantityDef.Fixed look && (step.Operation != LibraryOperation.Surveil || _library > look.Value))
            _worth += Math.Min(look.Value, _library);
    }

    internal void Add(EffectDef.KeywordAction step)
    {
        if (step.Action is KeywordActionKind.Incubate)
        {
            if (source is not null) _worth += step.InstructionValue(game, source, givesUp);
            return;
        }
        if (step.Action is not KeywordActionKind.Proliferate replicate) return;
        var count = replicate.ThenAgain ? 2 : (step.Amount as QuantityDef.Fixed)?.Value ?? 1;
        _worth += count * ProliferatePolicy.Worth(game, givesUp);
    }

    internal void Add(EffectDef.Destroy step)
    {
        if (step.Who is not Affected.Target || target is not Permanent { IsPresentOnBattlefield: true } victim
            || victim.HasEffectiveKeyword("Indestructible")) return;
        var value = SacrificeTradePolicy.Value(victim);
        _worth += victim.Controller == _you ? -value : value;
    }

    internal void Add(EffectDef.Exile step)
    {
        if (step.Who is not Affected.AttachedHost || source is null) return;
        if (AttachedHostActionWorth.ExileInSequence(game, source, givesUp) is { } value) _worth += value;
        else _failed = true;
    }

    internal static int DrawValue(Player recipient, int count)
    {
        var draws = PairedDrawPolicy.Expected(recipient, count);
        return draws <= recipient.Zones.Library.Count ? DrawValue(draws) : 0;
    }

    private static int DrawValue(int draws) => CreatureSacrificeActivationPolicy.PointsPerCard * draws;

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
        _worth += DrawValue(draws);
    }

    private void LoseLife(Player recipient, int amount)
    {
        if (amount <= 0 || recipient.HasLost || recipient.Replacements?.Prohibits(new LifeLossIntent(recipient, amount)) == true)
            return;
        ChangeLife(recipient, -amount);
    }

    private void GainLife(Player recipient, int amount)
    {
        // CR 614.6: a gain can be replaced with a loss.
        var change = recipient.PreviewLifeGain(amount);
        if (change < 0) LoseLife(recipient, -change);
        else ChangeLife(recipient, change);
    }

    private void ChangeLife(Player recipient, int change)
    {
        if (recipient == _you)
        {
            _life += change;
            return;
        }
        _otherLife ??= [];
        _otherLife[recipient] = _otherLife.GetValueOrDefault(recipient, recipient.LifeTotal) + change;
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
