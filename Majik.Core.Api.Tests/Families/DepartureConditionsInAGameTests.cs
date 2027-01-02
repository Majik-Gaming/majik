using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("initially false conditions and conditions that change before resolution")]
public sealed class DepartureConditionsInAGameTests
{
    [Theory]
    [InlineData("Angelic Sleuth")]
    [InlineData("Attendant of Vraska")]
    [InlineData("Basri's Lieutenant")]
    [InlineData("Blowfly Infestation")]
    [InlineData("Deathknell Berserker")]
    [InlineData("Dragonfly Swarm")]
    [InlineData("Promising Duskmage")]
    [InlineData("Slaughterhouse Bouncer")]
    [InlineData("Walltop Sentries")]
    public async Task ThePrintedConditionAndInstructionHaveAGame(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(card), line => line.RecordText.Contains(" dies, if ", StringComparison.Ordinal)
            || line.RecordText.Contains(" leaves the battlefield, if ", StringComparison.Ordinal));
        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(card, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(TriggeredLineFamily.FrameOn(card, reading));
        Assert.True(DepartureConditionCardGame.Plays(frame));

        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        await DepartureConditionCardGame.PlayFixture(game, frame, frame);
    }

    private const string Duskmage = "Promising Duskmage";
    private const string Draw = "When this creature dies, if it had a +1/+1 counter on it, draw a card.";

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task TheDrawUsesTheCountersOfTheDepartedIncarnation(int counters)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var host = new CardEntity { Name = Duskmage, TypeLine = "Creature — Human Warlock", OracleText = Draw };
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(Draw, host, out _);
        frame.Should().NotBeNull();
        var def = CardDefinition.Creature(Duskmage, "{2}{B}", 2, 3).WithAbility(frame!).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(def, game.Alice));
        if (counters != 0) source.Counters.Add(CounterType.PlusOnePlusOne, counters);
        var top = game.Alice.Zones.Library.GetCards().First();

        game.Leave(source, ZoneType.Graveyard);

        game.Services.Triggers.PendingCount.Should().Be(counters == 0 ? 0 : 1);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.GetCards().Should().Equal(counters == 0 ? [] : [top]);
    }
}
