using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What entered this turn decides which side these cards serve (CR 400.7): both bots wait while that is not
/// their own.</summary>
[OwnCardRows("Which side both bots use the cards for, not what their lines do")]
public sealed class RecentEntrantBotsInAGameTests
{
    public static TheoryData<string, string, string, int, int, bool> Activations()
    {
        var rows = new TheoryData<string, string, string, int, int, bool>();
        foreach (var (name, mana, entrant) in new[]
        {
            ("Guinan, Ancient Advisor", "1", "Memnite"), ("Raucous Entertainer", "1", "Memnite"),
            ("Novijen, Heart of Progress", "GU", "Memnite"), ("Oran-Rief, the Vastwood", "", "Llanowar Elves"),
            ("Drannith Ruins", "2", "Memnite"), ("Ruins of Oran-Rief", "", "Memnite"),
        })
            foreach (var seats in new[] { 2, 4 })
                foreach (var client in new[] { false, true })
                {
                    rows.Add(name, mana, entrant, seats, 0, client);
                    rows.Add(name, mana, entrant, seats, 1, client);
                }
        return rows;
    }

    [Theory]
    [MemberData(nameof(Activations))]
    public async Task ABotNeverPaysToGiveCountersOnlyToOpponents(string name, string mana, string entrant, int seats, int opposing,
        bool clientBot)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, EnteredThisTurnInAGameTests.Build(game, name));
        game.Place(you, entrant);
        for (var i = 0; i < opposing; i++) await game.EnterAsync(game.Players[^1], entrant);
        if (mana.Length > 0) game.AddMana(you, mana);

        Assert.IsType<PriorityAction.PassAction>(await Bot(game, clientBot).ChoosePriorityActionAsync(game.Context(you)));
    }

    [Theory]
    [InlineData("Raucous Entertainer", "1", "Memnite", 1, 2, true)]
    [InlineData("Novijen, Heart of Progress", "GU", "Memnite", 2, 1, true)]
    [InlineData("Novijen, Heart of Progress", "GU", "Memnite", 1, 2, false)]
    [InlineData("Oran-Rief, the Vastwood", "", "Llanowar Elves", 1, 0, true)]
    [InlineData("Drannith Ruins", "2", "Memnite", 1, 2, true)]
    [InlineData("Ruins of Oran-Rief", "", "Memnite", 1, 2, true)]
    public async Task TheEnginesBotUsesThemWhenItsOwnSideGainsMore(string name, string mana, string entrant, int own, int opposing,
        bool uses)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = EnteredThisTurnInAGameTests.NewGame(seats);
            var you = game.Alice;
            game.SetTurn(you);
            var source = game.Place(you, EnteredThisTurnInAGameTests.Build(game, name));
            for (var i = 0; i < own; i++) await game.EnterAsync(you, entrant);
            for (var i = 0; i < opposing; i++) await game.EnterAsync(game.Players[^1], entrant);
            if (mana.Length > 0) game.AddMana(you, mana);

            var action = await Bot(game, clientBot: false).ChoosePriorityActionAsync(game.Context(you));

            Assert.Equal(uses, action is PriorityAction.ActivateAbility { Ability: var ability } && ReferenceEquals(ability.Source, source));
        }
    }

    // CR 400.3, 603.6a: she returns every other nonland permanent that entered this turn, whoever's it is.
    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, true)]
    [InlineData(0, 1, true)]
    [InlineData(0, 0, true)]
    public async Task BothBotsHoldRenetWhileSheWouldOnlyReturnTheirOwn(int own, int opposing, bool casts)
    {
        foreach (var seats in new[] { 2, 4 })
            foreach (var clientBot in new[] { false, true })
            {
                using var game = EnteredThisTurnInAGameTests.NewGame(seats);
                var you = game.Alice;
                game.SetTurn(you);
                game.Place(you, "Renet, Temporal Apprentice", ZoneType.Hand);
                for (var i = 0; i < 5; i++) game.Place(you, "Island");
                for (var i = 0; i < own; i++) await game.EnterAsync(you, "Grizzly Bears");
                for (var i = 0; i < opposing; i++) await game.EnterAsync(game.Players[^1], "Colossal Dreadmaw");

                var action = await Bot(game, clientBot).ChoosePriorityActionAsync(game.Context(you));

                Assert.True(casts == action is not PriorityAction.PassAction, $"{seats} seats, client's bot {clientBot}: {action}");
            }
    }

    private static IPlayerAgent Bot(TestSupport.TestGame game, bool clientBot) =>
        clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
}
