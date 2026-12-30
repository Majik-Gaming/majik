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
internal ref struct BoundStepWorth(GameContext game, Permanent permanent, bool friendly)
{
    private readonly int _body = Math.Max(1, SacrificeTradePolicy.Value(permanent));
    private bool _tapped = permanent.IsTapped;
    private int _stun = permanent.Counters.Count(CounterType.Stun);
    private int _worth;

    internal static int For(EffectDef.Instructions joined, GameContext game, Permanent permanent, bool source)
    {
        if (!permanent.IsPresentOnBattlefield) return 0;
        var friendly = !ContextOpponents.AreOpposed(game.Self, permanent.Controller);
        var forecast = new BoundStepWorth(game, permanent, friendly);
        foreach (var step in joined.Steps)
        {
            var who = OrderedSteps.ChangedPermanent(step);
            if (source ? who is Affected.ThisObject : who is Affected.Target)
                step.ProjectBoundStep(ref forecast);
        }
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
        if (TurnChangePolicy.WorthOfATrade(change, permanent, game.Self) is > 0)
            _worth += (friendly ? 1 : -1) * SacrificeTradePolicy.Value(permanent);
        else if (toughness < 0 && permanent.GetEffectiveToughness() + toughness <= 0)
            _worth -= SacrificeTradePolicy.Value(permanent);
        else _worth += power + toughness + granted;
    }
}
