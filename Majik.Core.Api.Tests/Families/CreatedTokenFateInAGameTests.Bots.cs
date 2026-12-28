using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CreatedTokenFateInAGameTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothBotsHoldATemporaryBlockerAndCastTheirHastyAttackers(bool shipped)
    {
        using var game = TableWithDeck(2);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Island");
        game.Place(you, "Mountain");
        game.Place(you, "Mountain");
        game.Place(you, "Tidal Wave", ZoneType.Hand);
        game.AddMana(you, "4UR");
        IPlayerAgent agent = shipped ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent();
        game.SetAgent(you, agent);

        Assert.Equal(PriorityAction.Pass, await agent.ChoosePriorityActionAsync(game.Context(you)));
        var sorcery = game.Place(you, "Thatcher Revolt", ZoneType.Hand);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(sorcery, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(3, Tokens(game).Length);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(Tokens(game));
    }
}
