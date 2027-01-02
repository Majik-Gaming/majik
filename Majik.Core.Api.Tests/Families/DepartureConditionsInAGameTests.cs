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
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("initially false conditions and conditions that change before resolution")]
public sealed class DepartureConditionsInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Angelic Sleuth")]
    [InlineData("Attendant of Vraska")]
    [InlineData("Basri's Lieutenant")]
    [InlineData("Blowfly Infestation")]
    [InlineData("Burning-Eye Zubera")]
    [InlineData("Deathknell Berserker")]
    [InlineData("Dragonfly Swarm")]
    [InlineData("Guildsworn Prowler")]
    [InlineData("Hawkeye, Avenging Archer")]
    [InlineData("Promising Duskmage")]
    [InlineData("Rushing-Tide Zubera")]
    [InlineData("Slaughterhouse Bouncer")]
    [InlineData("Sphinx of False Conclusions")]
    [InlineData("Urza's Miter")]
    [InlineData("Vaultborn Tyrant")]
    [InlineData("Walltop Sentries")]
    public async Task ThePrintedConditionAndInstructionHaveAGame(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(card), line => line.RecordText.Contains(" dies, if ", StringComparison.Ordinal)
            || line.RecordText.Contains(" leaves the battlefield, if ", StringComparison.Ordinal)
            || line.RecordText.Contains(" graveyard from the battlefield, if ", StringComparison.Ordinal));
        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(card, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(TriggeredLineFamily.FrameOn(card, reading));
        Assert.True(DepartureConditionCardGame.Plays(frame));

        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        await DepartureConditionCardGame.PlayFixture(game, frame, frame);
    }

    [Theory]
    [InlineData("Angelic Sleuth", "another permanent", null)]
    [InlineData("Grakmaw, Skyclave Ravager", "another creature", null)]
    [InlineData("Basri's Lieutenant", "another creature you control", TriggerPlayer.AnOpponent)]
    public async Task TheWrongDepartingSubjectFailsByAssertion(string name, string phrase, TriggerPlayer? otherController)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var original = Assert.Single(PrintedLines.Of(card), line =>
            line.RecordText.Contains(phrase, StringComparison.Ordinal) && line.RecordText.Contains(", if it had ", StringComparison.Ordinal));
        var expected = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadLine<TriggeredAbilityDef>(original.RecordText, card, out _));
        var watched = Assert.IsType<TriggerDef.ObjectLeaves>(expected.When);
        var changedEvent = otherController is { } whose ? watched with { Whose = whose } : watched with { Another = false };
        var mutated = new TriggeredAbilityDef(changedEvent, expected.Effect, expected.Targets)
        {
            If = expected.If,
            Optional = expected.Optional,
            Word = expected.Word,
        };

        using var correct = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        await DepartureConditionCardGame.PlayFixture(correct, expected, expected);
        using var mutatedGame = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        await Assert.ThrowsAnyAsync<XunitException>(() => DepartureConditionCardGame.PlayFixture(mutatedGame, expected, mutated));

        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(card, original));
        await new WatchedDeathInAGameTests(output).EveryReadingTriggersOnTheDeathsItsWordsName(reading);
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
