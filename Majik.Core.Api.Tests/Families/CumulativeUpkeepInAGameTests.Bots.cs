using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CumulativeUpkeepInAGameTests
{
    [Theory]
    // A little life keeps a strong creature while nobody can attack for the rest.
    [InlineData("Gallowbraid", 0, 10, 20, null, 0, null, 0, true)]
    [InlineData("Gallowbraid", 0, 4, 20, null, 0, null, 0, true)]
    [InlineData("Gallowbraid", 2, 7, 20, null, 0, null, 0, false)]
    [InlineData("Inner Sanctum", 0, 5, 20, null, 0, null, 0, false)]
    [InlineData("Inner Sanctum", 1, 14, 20, "Grizzly Bears", 5, null, 0, false)]
    [InlineData("Inner Sanctum", 1, 15, 20, "Grizzly Bears", 5, null, 0, true)]
    // The attack that wins now is worth more mana than the creature.
    [InlineData("Illusionary Forces", 5, 20, 4, null, 0, "Island", 6, true)]
    [InlineData("Illusionary Forces", 5, 20, 5, null, 0, "Island", 6, false)]
    [InlineData("Polar Kraken", 6, 20, 11, null, 0, "Island", 7, true)]
    [InlineData("Polar Kraken", 6, 20, 12, null, 0, "Island", 7, false)]
    // The life that Illusions takes with it would leave its controller to the next attack.
    [InlineData("Illusions of Grandeur", 2, 25, 20, "Uktabi Efreet", 1, "Island", 6, true)]
    [InlineData("Illusions of Grandeur", 2, 26, 20, "Uktabi Efreet", 1, "Island", 6, false)]
    public async Task BotsWeighAnUpkeepAgainstTheBoard(string name, int ages, int life, int opposingLife,
        string? attacker, int attackers, string? land, int lands, bool pays)
    {
        foreach (var clientBot in new[] { false, true })
            foreach (var fourSeats in new[] { false, true })
            {
                using var game = BotTable(clientBot, fourSeats, life, opposingLife);
                var you = game.Alice;
                var source = (Permanent)game.Place(you, name);
                source.ClearSummoningSickness();
                if (ages > 0) CountersService.Add(source, CounterType.Age, ages);
                for (var i = 0; i < attackers; ++i) game.Place(game.Bob, attacker!);
                for (var i = 0; i < lands; ++i) game.Place(you, land!);
                game.SetTurn(you, turn: 5);
                await game.BeginStepAsync(StepStateType.Upkeep);

                Assert.Equal(pays, source.IsPresentOnBattlefield);
            }
    }

    [Theory]
    [InlineData("Phyrexian Soulgorger", 20, null, 0, false)]
    [InlineData("Phyrexian Soulgorger", 20, "Grizzly Bears", 0, true)]
    [InlineData("Phyrexian Soulgorger", 4, null, 2, true)] // It blocks for a bot that would die.
    [InlineData("Inner Sanctum", 5, null, 0, false)]
    [InlineData("Inner Sanctum", 20, null, 0, true)]
    [InlineData("Gallowbraid", 1, null, 0, false)]
    [InlineData("Gallowbraid", 8, null, 0, true)]
    public async Task BotsCastOnlyWhatTheyWouldKeepAtTheNextUpkeep(string name, int life, string? beside, int attackers, bool casts)
    {
        foreach (var clientBot in new[] { false, true })
            foreach (var fourSeats in new[] { false, true })
            {
                using var game = BotTable(clientBot, fourSeats, life, 20);
                var you = game.Alice;
                var source = game.Place(you, name, ZoneType.Hand);
                if (beside is not null) game.Place(you, beside);
                for (var i = 0; i < attackers; ++i) game.Place(game.Bob, "Grizzly Bears");
                game.SetTurn(you, turn: 5);
                game.AddMana(you, source.ManaCost!);
                await game.ResolveAsync();

                Assert.Equal(casts ? ZoneType.Battlefield : ZoneType.Hand, source.Zone);
            }
    }

    // CR 603.3b: the lands pay for one of the two, and losing Illusions loses the game.
    [Theory]
    [InlineData("Illusions of Grandeur", "Arctic Wolves")]
    [InlineData("Arctic Wolves", "Illusions of Grandeur")]
    public async Task BotsPayFirstForThePermanentTheyCannotLose(string first, string second)
    {
        foreach (var clientBot in new[] { false, true })
            foreach (var fourSeats in new[] { false, true })
            {
                using var game = BotTable(clientBot, fourSeats, life: 15, opposingLife: 20);
                var you = game.Alice;
                var permanents = new[] { first, second }.Select(name => game.Place(you, name)).ToArray();
                game.Place(you, "Island");
                game.Place(you, "Island");
                game.SetTurn(you, turn: 5);
                await game.BeginStepAsync(StepStateType.Upkeep);

                Assert.False(you.HasLost);
                Assert.Equal("Illusions of Grandeur", Assert.Single(permanents, card => card.Zone == ZoneType.Battlefield).Name);
            }
    }

    private static TestGame BotTable(bool clientBot, bool fourSeats, int life, int opposingLife)
    {
        const int seed = 53;
        var deck = new TestSeat(Life: opposingLife, Deck: Enumerable.Repeat("Wastes", 8).ToArray());
        var game = new TestGame(deck with { Life = life }, deck, fourSeats ? deck : null, seed,
            dave: fourSeats ? deck : null, playersGame: true);
        game.SetAgent(game.Alice, clientBot ? BotSeat.Create(game.Alice, "Midrange", seed) : new HeuristicBotAgent());
        return game;
    }
}
