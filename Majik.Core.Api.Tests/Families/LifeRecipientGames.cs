using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeRecipientGames
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task AjaniOffersOneChoiceAtUpkeep(int seats, bool accept)
    {
        const string name = "Ajani's Mantra";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: ReadCard(name));
        game.Place(game.Alice, name);
        game.SetTurn(game.Alice);
        var events = game.Record<LifeChangedEvent>();
        game.Script(game.Alice).QueueYesNo(accept);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Assert.Single(game.Services.Stack.GetAll());
            Assert.Empty(events);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(20 + (accept ? 1 : 0), game.Alice.LifeTotal);
        Assert.Equal(accept ? 1 : 0, events.Count);
    }

    private static IReadOnlyDictionary<string, CardDefinition> ReadCard(string name)
    {
        var reading = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(reading.Card is not null, string.Join(" | ", reading.Refusals));
        return new Dictionary<string, CardDefinition> { [name] = reading.Card!.Definition };
    }
}
