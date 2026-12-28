using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalTopRevealInAGameTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task BotsCanTakeAnArtifactTheyKeptOrOfferToRevealAnUnknownTop(bool shipped, bool seen)
    {
        using var game = NewGame(4, seen ? ["Forest", Artifact, "Island"] : ["Forest", "Island", Artifact]);
        var you = game.Alice;
        var source = Prepare(game, you);
        game.SetTurn(game.Players[^1], StepStateType.End);
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var revealed = game.Record<CardRevealedEvent>();

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(Ability(source), action.Ability);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal(Artifact, Assert.Single(you.Zones.Hand.CardsView).Name);
        Assert.Equal(Artifact, Assert.Single(revealed, e => e.Viewers is null).Card.Name);
        Assert.Equal(seen ? 1 : 2, you.Zones.Graveyard.CardsView.Count);
        Assert.Equal(0, Counters(source));
    }
}
