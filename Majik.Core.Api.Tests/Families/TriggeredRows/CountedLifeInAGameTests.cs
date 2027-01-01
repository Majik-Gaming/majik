using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CountedLifeInAGameTests
{
    [Theory]
    [InlineData(2, "Llanowar Elves", 3)]
    [InlineData(4, "Kalonian Tusker", 4)]
    public async Task DiscipleCountsSurvivingGreenSymbolsIncludingItsOwn(int seats, string survivor, int gain)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Alice, survivor);
        var leaving = game.Place(game.Alice, "Elvish Mystic");
        game.Place(game.Bob, "Kalonian Tusker");

        var printed = EmbeddedCardRepository.Shared.GetByName("Nylea's Disciple")!;
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(PrintedLines.Of(printed)[1].Text, printed, out _);
        var definition = CardDefinition.Creature(printed.Name, "{2}{G}{G}", 3, 3);
        if (frame is not null) definition.WithAbility(frame);
        await game.EnterAsync(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(leaving, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        Assert.Equal(20 + gain, game.Alice.LifeTotal);
        Assert.All(game.Game.PlayersAsSetUp.Skip(1), seat => Assert.Equal(20, seat.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReflectionsReadEachOpponentsOwnLossAgain(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        const string name = "Wound Reflection";
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var frame = Assert.IsType<TriggeredAbilityDef>(
            Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(PrintedLines.Of(printed)[1].Text, printed, out _));
        var definition = CardDefinition.Enchantment(name, "{5}{B}").WithAbility(frame).Build();
        for (var i = 0; i < 2; i++)
            await game.EnterAsync(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));

        game.SetTurn(game.Alice);
        using (game.Game.EnterScope())
        {
            Fx.LoseLife(game.Alice, 1);
            for (var i = 1; i < game.Players.Count; i++)
                Fx.LoseLife(game.Players[i], i);
            Fx.GainLife(game.Bob, 2);
        }

        var changes = game.Record<LifeChangedEvent>();
        await game.BeginStepAsync(StepStateType.End);

        Assert.Equal(19, game.Alice.LifeTotal);
        for (var i = 1; i < game.Players.Count; i++)
            Assert.Equal(20 - 4 * i + (i == 1 ? 2 : 0), game.Players[i].LifeTotal);
        Assert.Equal(2 * (seats - 1), changes.Count);
    }
}
