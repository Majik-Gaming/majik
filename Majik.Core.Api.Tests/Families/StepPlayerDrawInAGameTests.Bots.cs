using Majik.Bot;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StepPlayerDrawInAGameTests
{
    [Theory]
    [InlineData(false, 2, false, false)]
    [InlineData(true, 2, false, false)]
    [InlineData(false, 2, true, true)]
    [InlineData(true, 2, true, true)]
    [InlineData(false, 4, false, false)]
    [InlineData(true, 4, false, false)]
    [InlineData(false, 4, true, true)]
    [InlineData(true, 4, true, true)]
    public async Task BothBotsPriceTheCardsTheyGiveOpponents(bool desktop, int seats, bool opponentsHaveFullHands, bool casts)
    {
        using var game = Stocked(seats);
        var bot = game.Alice;
        var mine = game.Place(bot, Mine, ZoneType.Hand);
        if (opponentsHaveFullHands)
            foreach (var foe in game.Players.Skip(1))
                for (var i = 0; i < 7; i++) game.Place(foe, "Island", ZoneType.Hand);
        game.SetTurn(bot);
        game.Place(bot, "Island");
        game.Place(bot, "Island");
        game.AddMana(bot, "UU");
        game.SetAgent(bot, StepBot(game, desktop));

        await game.ResolveAsync();

        Assert.Equal(casts ? ZoneType.Battlefield : ZoneType.Hand, mine.Zone);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsWaitForTheEndStepBeforeTheirTurnWhenTheDrawSourceHasFlash(bool desktop, int seats)
    {
        using var game = Stocked(seats);
        var self = game.Alice;
        var dictate = game.Place(self, "Dictate of Kruphix", ZoneType.Hand);
        foreach (var foe in game.Players.Skip(1))
            for (var i = 0; i < 7; i++) game.Place(foe, "Island", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(self, "Island");
        game.SetAgent(self, StepBot(game, desktop));

        game.SetTurn(self);
        game.AddMana(self, "UUU");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, dictate.Zone);

        game.SetTurn(game.Players[^1], StepStateType.End);
        game.AddMana(self, "UUU");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, dictate.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsPreferToTapTheMineBeforeAnOpponentsDraw(bool desktop)
    {
        using var game = Stocked(4);
        var relic = game.Place(game.Alice, "Darksteel Relic");
        var mine = game.Place(game.Alice, Mine);
        var request = new ChoiceRequest(ChoiceKind.PickN, "Tap an artifact", 1, 1, [relic, mine])
        {
            Chooser = game.Alice,
            Tap = TapRequirement.Exactly(1),
        };
        var bot = StepBot(game, desktop);
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        Assert.Same(mine, Assert.Single(await bot.ChooseAsync(game.Context(game.Alice), request)));
        game.SetTurn(game.Alice, StepStateType.Upkeep);
        Assert.Same(relic, Assert.Single(await bot.ChooseAsync(game.Context(game.Alice), request)));
        game.SetTurn(game.Alice, StepStateType.Draw);
        Assert.Same(relic, Assert.Single(await bot.ChooseAsync(game.Context(game.Alice), request)));
    }

    private static IPlayerAgent StepBot(TestGame game, bool desktop) => desktop
        ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();
}
