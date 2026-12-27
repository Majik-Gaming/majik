using Majik.Core.Cards;
using Majik.Core.Effects;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial record PrintedActivation
{
    internal bool Fights { get; init; }

    private static bool IsFight(string instruction) => instruction is
        "Target creature you control fights target creature you don't control"
        or "Target creature you control fights target creature an opponent controls"
        or "Target creature you control fights another target creature";
}

internal sealed partial class SimpleActivationGame
{
    private Permanent? _firstFighter;
    private Permanent? _secondFighter;

    private void ArrangeFight()
    {
        var secondController = _line.Contains(" fights another target creature", StringComparison.Ordinal)
            ? _you : _game.Players.Last(seat => seat != _you);
        _firstFighter = _game.Place(_you, new Creature("First Fighter", "", 1, 6));
        _secondFighter = _game.Place(secondController, new Creature("Second Fighter", "", 2, 6));
    }

    private void QueueFighters()
    {
        if (_firstFighter is null || _secondFighter is null) return;
        _game.Script(_you).QueueTargets([_firstFighter]);
        _game.Script(_you).QueueTargets([_secondFighter]);
    }

    internal void PreventFightDamage() =>
        _game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(_firstFighter!, 2));

    private void CheckFighters(bool prevented = false)
    {
        if (_firstFighter is null || _secondFighter is null) return;
        Assert.Equal(prevented ? 0 : 2, _firstFighter.MarkedDamage);
        Assert.Equal(1, _secondFighter.MarkedDamage);
    }
}
