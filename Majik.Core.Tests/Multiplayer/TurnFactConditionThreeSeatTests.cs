using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// Conditions of a triggered ability at a table of three (CR 102.2, 603.4): the
/// third seat alone makes "an opponent …" true, its creature can be the target,
/// and an instruction for each opponent reaches both.
/// </summary>
public class TurnFactConditionThreeSeatTests
{
    private const OpponentWordings An = OpponentWordings.AnOpponent;
    private const OpponentWordings Each = OpponentWordings.EachOpponent;

    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    private IEnumerable<string> AliceHasOnBattlefield => Alice.Zones.Battlefield.GetCards().Select(c => c.Name);

    private async Task DoAsync(Action what)
    {
        _game.PushSpell(Alice, new Sorcery("Probe", "{0}"), new Effect("probe", what));
        await _game.ResolveAsync();
    }

    private Task DepartAsync() => DoAsync(() => Fx.Sacrifice(_game.Place(Alice, "Ornithopter")));

    [Theory]
    [ThreeSeatCase("Loyal Warhound", 2, An, "Plains")]
    [ThreeSeatCase("Scouting Hawk", 2, An, "Plains")]
    [ThreeSeatCase("Space Marine Scout", 2, An, "Plains")]
    [ThreeSeatCase("Sunstar Expansionist", 1, An, "Lander Token")]
    [ThreeSeatCase("Ticket Tortoise", 2, An, "Treasure Token")]
    public async Task WhenItEnters_TheThirdSeatAloneHasMoreLands(string card, string brings)
    {
        _game.Place(Carol, "Forest");
        _game.Place(Alice, "Plains", ZoneType.Library);
        _game.Script(Alice).QueueYesNo(true);

        await _game.EnterAsync(Alice, card);
        await _game.ResolveAsync();

        AliceHasOnBattlefield.Should().Contain(brings, "Carol controls more lands than Alice");
    }

    [Fact]
    [ThreeSeatProof("Land Tax", 1, An)]
    public async Task LandTax_TheThirdSeatAloneHasMoreLands()
    {
        _game.Place(Carol, "Forest");
        for (var i = 0; i < 3; i++) _game.Place(Alice, "Plains", ZoneType.Library);
        _game.Place(Alice, "Land Tax");
        _game.Script(Alice).QueueYesNo(true);
        _game.SetTurn(Alice, StepStateType.Untap, 2);

        await _game.BeginStepAsync(StepStateType.Upkeep);

        Alice.Zones.Hand.GetCards().Should().Contain(c => c.Name == "Plains", "Carol controls more lands than Alice");
    }

    [Theory]
    [ThreeSeatCase("Deadeye Harpooner", 1, An)]
    [ThreeSeatCase("Vengeful Rebel", 1, An)]
    public async Task Revolt_TheThirdSeatsCreatureCanBeTheTarget(string card)
    {
        var bears = (Permanent)_game.Place(Carol, "Grizzly Bears");
        bears.Tap();
        await DepartAsync();
        _game.Script(Alice).QueueTargets([bears]);

        await _game.EnterAsync(Alice, card);
        await _game.ResolveAsync();

        Carol.Zones.Graveyard.GetCards().Should().Contain(bears, "the only creature an opponent controls is Carol's");
    }

    [Fact]
    [ThreeSeatProof("Bat Whisperer", 1, An)]
    public async Task BatWhisperer_TheThirdSeatAloneLostLife()
    {
        await DoAsync(() => Fx.LoseLife(Carol, 1));

        await _game.EnterAsync(Alice, "Bat Whisperer");
        await _game.ResolveAsync();

        AliceHasOnBattlefield.Should().Contain("Bat Token");
    }

    [Fact]
    [ThreeSeatProof("Indulging Patrician", 3, Each)]
    public async Task IndulgingPatrician_EachOpponentLosesThree()
    {
        _game.Place(Alice, "Indulging Patrician");
        _game.SetTurn(Alice);
        await DoAsync(() => Fx.GainLife(Alice, 3));

        await _game.BeginStepAsync(StepStateType.End);

        Bob.LifeTotal.Should().Be(17);
        Carol.LifeTotal.Should().Be(17);
    }

    [Fact]
    [ThreeSeatProof("Vrock", 2, Each)]
    public async Task Vrock_EachOpponentLosesThree()
    {
        _game.Place(Alice, "Vrock");
        _game.SetTurn(Alice);
        await DepartAsync();

        await _game.BeginStepAsync(StepStateType.End);

        Bob.LifeTotal.Should().Be(17);
        Carol.LifeTotal.Should().Be(17);
    }
}
