using Majik.Bot;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed partial class ReturnCostCardInAGameTests
{
    [Theory]
    [InlineData(2, false, "plain")]
    [InlineData(2, true, "plain")]
    [InlineData(2, false, "entry")]
    [InlineData(2, true, "entry")]
    [InlineData(4, false, "removal")]
    [InlineData(4, true, "removal")]
    [InlineData(4, false, "stolen")]
    [InlineData(4, true, "stolen")]
    [InlineData(2, false, "dies")]
    [InlineData(2, true, "dies")]
    [InlineData(4, false, "borrowed")]
    [InlineData(4, true, "borrowed")]
    public async Task BothBotsPayForABenefitAndPickTheCreatureThatSuppliesIt(int seats, bool clientBot, string benefit)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, Guardian);
        var cheap = game.Place(game.Alice, "Memnite");
        var name = benefit switch { "entry" => Visionary, "dies" => "Doomed Dissenter", _ => Bears };
        var useful = (Permanent)game.Place(benefit == "borrowed" ? game.Bob : game.Alice, name);
        if (benefit == "removal") await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", useful);
        if (benefit == "stolen")
        {
            game.SetTurn(game.Bob);
            await ScenarioKit.Cast(game, game.Bob, "Act of Treason", "2R", useful);
        }
        if (benefit == "borrowed")
        {
            game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(useful, game.Alice));
            useful.Tap();
            game.SetTurn(game.Bob, StepStateType.PostCombatMain);
            await game.BeginStepAsync(StepStateType.End);
        }
        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        game.AddMana(game.Alice, "CCCC");
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.Empty(sacrifices);

        if (benefit == "plain")
        {
            Assert.IsType<PriorityAction.PassAction>(action);
            return;
        }

        var activate = Assert.IsType<PriorityAction.ActivateAbility>(action);
        Assert.Same(source, activate.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, activate));
        Assert.Same(useful, Assert.Single(sacrifices).SacrificedCard);
        Assert.Equal(ZoneType.Battlefield, cheap.Zone);
        await game.ResolveAsync();
        if (benefit == "borrowed") await game.RunTurnAsync(game.Carol);
        else await End(game);
        Assert.Equal(ZoneType.Battlefield, useful.Zone);
    }

    // CR 903.9a: a bot moves its own commander to the command zone, so its entry would not come again.
    [Theory]
    [InlineData(2, false, "entry")]
    [InlineData(2, true, "entry")]
    [InlineData(4, false, "removal")]
    [InlineData(4, true, "removal")]
    [InlineData(4, false, "stolen")]
    [InlineData(4, true, "stolen")]
    public async Task BothBotsGiveUpTheirCommanderOnlyToKeepItFromAnOpponent(int seats, bool clientBot, string situation)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest"], Commanders: ["Rishkar, Peema Renegade"]);
        using var game = Table(seats, GameFormat.Commander, seat);
        var source = game.Place(game.Alice, Guardian);
        game.Place(game.Alice, Bears);
        var commander = game.CommandersOf(game.Alice)[0];
        game.Place(game.Alice, commander);
        if (situation == "removal") await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", commander);
        if (situation == "stolen")
        {
            game.SetTurn(game.Bob);
            await ScenarioKit.Cast(game, game.Bob, "Act of Treason", "2R", commander);
        }
        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        game.AddMana(game.Alice, "CCCC");

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (situation != "stolen")
        {
            Assert.IsType<PriorityAction.PassAction>(action);
            return;
        }

        Assert.Same(source, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Command, commander.Zone);
    }
}
