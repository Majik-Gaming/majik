using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>"Draw, lose or gain X, where X is ..." at a table of three (CR 102.2, 102.3, 508.6).</summary>
public sealed class WhereXThreeSeatTests
{
    private const string Temple = "Northern Air Temple";

    private readonly TestGame _game = new(
        new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]),
        new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]),
        new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]));

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    private Card FixtureShrine() => (Card)DefinitionBuild.Build(
        CardDefinition.Enchantment("Fixture Shrine", "").WithSubtype(CardSubtype.Shrine).Build(), Alice);

    [Fact]
    [ThreeSeatProof(Temple, 1, OpponentWordings.EachOpponent)]
    public async Task NorthernAirTempleEntering_DrainsEachOpponentForTheShrines()
    {
        _game.Place(Alice, FixtureShrine());

        await _game.EnterAsync(Alice, Temple);
        await _game.ResolveAsync();

        (Alice.LifeTotal, Bob.LifeTotal, Carol.LifeTotal).Should().Be((22, 18, 18));
    }

    [Fact]
    [ThreeSeatProof(Temple, 2, OpponentWordings.EachOpponent)]
    public async Task AnotherShrineEntering_DrainsEachOpponentForOne()
    {
        _game.Place(Alice, Temple);

        _game.Enter(Alice, FixtureShrine());
        await _game.ResolveAsync();

        (Alice.LifeTotal, Bob.LifeTotal, Carol.LifeTotal).Should().Be((21, 19, 19));
    }

    [Fact]
    [ThreeSeatProof("Kurn, Son of Mogh", 2, OpponentWordings.AnOpponent)]
    public async Task KurnCountsEachOpponentAttacked()
    {
        var kurn = (Creature)_game.Place(Alice, "Kurn, Son of Mogh");
        var other = (Creature)_game.Place(Alice, "Grizzly Bears");
        kurn.ClearSummoningSickness();
        other.ClearSummoningSickness();
        _game.Script(Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(kurn, Carol), new AttackerDeclaration(other, Bob)]));

        await _game.PlayOnAsync(Alice, turn: 2, lastTurn: 2);

        Alice.LifeTotal.Should().Be(18, "Bob and Carol were attacked (CR 508.6)");
    }
}
