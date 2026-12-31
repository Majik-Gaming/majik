using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// The modes of a modal spell that name "your opponents", "an opponent" or "each opponent", at a table of three (CR 102.2,
/// 102.3, 700.2): Carol, the third seat, is reached as Bob is.
/// </summary>
public class ThreeSeatModalSpellTests
{
    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    private async Task Cast(string card, int mode, params object[] targets)
    {
        _game.SetTurn(Alice);
        var spell = _game.Place(Alice, card, ZoneType.Hand);
        _game.AddMana(Alice, "{W}{W}{W}{U}{B}{B}{B}{R}{R}{R}{G}{G}{G}{C}{C}{C}");
        _game.Script(Alice).QueueMode(mode);
        (await _game.CastAsync(Alice, spell, targets)).Should().BeTrue();
        await _game.ResolveAsync();
        _game.CheckStateBasedActions();
    }

    [Theory]
    [ThreeSeatCase("Fulminous Forte", 1, OpponentWordings.AnOpponent, 0, ModeArgument = 0)]
    [ThreeSeatCase("Iroh's Demonstration", 1, OpponentWordings.AnOpponent, 0, ModeArgument = 0)]
    public async Task DamageToYourOpponentsCreatures_ReachesBoth(string card, int mode)
    {
        var mine = _game.Place(Alice, "Llanowar Elves");
        var bobs = _game.Place(Bob, "Llanowar Elves");
        var carols = _game.Place(Carol, "Llanowar Elves");

        await Cast(card, mode);

        bobs.Zone.Should().Be(ZoneType.Graveyard);
        carols.Zone.Should().Be(ZoneType.Graveyard);
        mine.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [ThreeSeatCase("Plow Through", 1, OpponentWordings.AnOpponent, 0, ModeArgument = 0)]
    public async Task AFight_TakesACreatureOfTheThirdSeat(string card, int mode)
    {
        var mine = _game.Place(Alice, "Craw Wurm");
        var carols = _game.Place(Carol, "Grizzly Bears");

        await Cast(card, mode, mine, carols);

        carols.Zone.Should().Be(ZoneType.Graveyard);
        ((Creature)mine).Damage.Should().Be(2);
    }

    [Theory]
    [ThreeSeatCase("Maestros Charm", 1, OpponentWordings.EachOpponent, 1, ModeArgument = 0)]
    [ThreeSeatCase("Silverquill Charm", 1, OpponentWordings.EachOpponent, 2, ModeArgument = 0)]
    public async Task EachOpponentLosesLife_BothDo(string card, int mode)
    {
        var (alice, bob, carol) = (Alice.LifeTotal, Bob.LifeTotal, Carol.LifeTotal);

        await Cast(card, mode);

        (Alice.LifeTotal, Bob.LifeTotal, Carol.LifeTotal).Should().Be((alice + 3, bob - 3, carol - 3));
    }
}
