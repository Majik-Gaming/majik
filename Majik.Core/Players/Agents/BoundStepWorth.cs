using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Services;

namespace Majik.Core.Players.Agents;

/// <summary>Values the ordered changes to one permanent against its public state (CR 122.1d, 608.2c).</summary>
internal ref struct BoundStepWorth(GameContext game, Permanent permanent, bool friendly, bool source, bool sacrifice)
{
    private readonly int _body = Math.Max(1, SacrificeTradePolicy.Value(permanent));
    private bool _tapped = permanent.IsTapped;
    private int _stun = permanent.Counters.Count(CounterType.Stun);
    private int _worth;

    internal static int For(EffectDef.Instructions joined, GameContext game, Permanent permanent, bool source,
        bool sacrifice = false)
    {
        if (!permanent.IsPresentOnBattlefield) return 0;
        if (PermanentBanWorth.ThisTurn(joined) is { } ban)
            return source ? 0 : PermanentBanWorth.UntilCleanup(game, permanent, ban, joined.Steps.Any(step => step is EffectDef.Tap));
        var friendly = !ContextOpponents.AreOpposed(game.Self, permanent.Controller);
        var forecast = new BoundStepWorth(game, permanent, friendly, source, sacrifice);
        foreach (var step in joined.Steps)
        {
            var who = OrderedSteps.ChangedPermanent(step);
            if (source ? who is Affected.ThisObject : who is Affected.Target)
                step.ProjectBoundStep(ref forecast);
        }
        return friendly ? forecast._worth : -forecast._worth;
    }

    internal static int ForStep(EffectDef step, GameContext game, Permanent permanent)
    {
        var friendly = !ContextOpponents.AreOpposed(game.Self, permanent.Controller);
        var forecast = new BoundStepWorth(game, permanent, friendly, source: false, sacrifice: false);
        step.ProjectBoundStep(ref forecast);
        return friendly ? forecast._worth : -forecast._worth;
    }

    internal void Tap()
    {
        if (_tapped) return;
        _tapped = true;
        _worth -= _body;
    }

    internal void Untap()
    {
        if (!_tapped) return;
        if (_stun > 0) _stun--;
        else _tapped = false;
        _worth += _body;
    }

    internal void Attach(EffectDef.CreateRole role)
    {
        var value = role.InstructionTargetValue(game, permanent) ?? 0;
        _worth += friendly ? value : -value;
    }

    internal void Ban(EffectDef.PermanentBan ban) => _worth -= PermanentBanWorth.Lasting(game.Self, permanent, ban.Rules);

    // CR 509.1b. Damage that nothing can block, and the game when it is the last of a player's life.
    internal void Evade()
    {
        var damage = TurnChangeWorth.Unblockable(game, permanent);
        _worth += TurnChangeWorth.UnblockedDefeats(game, permanent, damage) ? SacrificeGain.Win : damage;
    }

    // CR 603.7: it is gone after the combat or the turn. One that is leaving anyway loses nothing more.
    internal void Depart(TokenFateAction action)
    {
        if (DelayedCombatValue.WillLeave(permanent, action, game.Self) && !SacrificeSituation.IsDoomed(permanent))
            _worth -= SacrificeTradePolicy.GiveUpValue(permanent);
    }

    internal void Recolor(EffectDef.ChangeColors change) =>
        _worth += (friendly ? 1 : -1) * ColorChangeWorth.Best(game, change, [permanent]).Value;

    internal void Put(EffectDef.PutCounters put)
    {
        if (put.Counter == CounterType.Stun)
        {
            if (!CountersService.CanPut(new CounterAddIntent(permanent, put.Counter, put.Count)
                { PutBy = game.Self, ByEffect = true })) return;
            _stun += put.Count;
            _worth -= _body * put.Count;
            return;
        }

        var counter = CounterPlacementWorth.Project(permanent, game.Self, put);
        // Against a permanent given up, a counter on the source counts what the plain counter does (SacrificeGain).
        if (sacrifice && source && counter > 0)
            counter = Math.Min(counter, CreatureSacrificeActivationPolicy.CounterBonus * put.Count);
        _worth += friendly ? counter : -counter;
    }

    internal void Change(EffectDef step)
    {
        if (TurnChangeRows.Of(step) is not { } change) return;
        var (power, toughness) = (change.Power, change.Toughness);
        var granted = 0;
        foreach (var keyword in change.Keywords)
            if (!permanent.HasEffectiveKeyword(keyword)) granted++;
        if (power == 0 && toughness == 0 && granted == 0) return;
        // An ability of the permanent itself can be activated again, so what is gone at cleanup pays for no cost before
        // its moment (CR 514.2).
        if (source && !TurnChangePolicy.ServesNow(change, permanent, game, sorcery: false)) return;
        if (TurnChangePolicy.WorthOfATrade(change, permanent, game.Self) is > 0)
            _worth += (friendly ? 1 : -1) * SacrificeTradePolicy.Value(permanent);
        else if (toughness < 0 && permanent.GetEffectiveToughness() + toughness <= 0)
            _worth -= SacrificeTradePolicy.Value(permanent);
        else _worth += power + toughness + granted;
    }
}
