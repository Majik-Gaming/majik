using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class EntrantComparisonInAGameTests
{
    [Fact]
    public async Task KimUsesHisPrintedRankAndSurnameAsTheSource()
    {
        const string name = "Ensign Harry Kim, Operations";
        using var game = new TestGame();
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var first = Assert.Single(PrintedLines.Of(printed), line => line.Number == 1);
        Assert.True(SelfReference.IsWholeReference("Ensign Kim", printed), printed.TypeLine);
        Assert.NotNull(ConditionPhrases.Condition("it has greater power than Ensign Kim", printed, onAttack: true,
            withEventObject: true, intervening: true));
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(first.Text, printed, out _);
        Assert.True(frame is not null, first.Text);
        var definition = CardDefinition.Creature(name, "{1}{W}", 1, 2).WithAbility(frame).Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(1, Counters(source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyTheLargerEntrantGrowsTheSource(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var frame = TriggerProductGame.Frame("Whenever another creature you control enters",
            "if it has greater power than this creature, put a +1/+1 counter on this creature");
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 2).WithAbility(frame).Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));

        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));

        game.Enter(game.Alice, "Hill Giant");
        await game.ResolveAsync();
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GrowthAfterEntryDoesNotStartATriggerAndShrinkageStopsOne(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var source = PutEvolveCreature(game);
        var equal = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(equal, 1, 1));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Empty(game.Services.Stack.GetAll());

        var larger = (Permanent)game.Enter(game.Alice, "Hill Giant");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Single(game.Services.Stack.GetAll());
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(larger, -1, -1));
        await game.ResolveAsync();
        Assert.Equal(0, Counters(source));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ToughnessMayQualifyAtEntryAndPowerAtResolution(bool blink)
    {
        using var game = new TestGame();
        var source = PutEvolveCreature(game);
        var entrant = (Permanent)game.Enter(game.Alice, "Wall of Wood");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Single(game.Services.Stack.GetAll());
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(entrant, 3, -1));
        if (blink)
        {
            var original = entrant.Ref;
            game.Leave(entrant, ZoneType.Exile);
            // The new object belongs to the opponent, so only the old firing will resolve.
            game.Services.Zones.MoveCard(entrant, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            Assert.NotEqual(original, entrant.Ref);
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(entrant, 0, -1));
        }

        await game.ResolveAsync();
        Assert.Equal(1, Counters(source));
    }

    [Fact]
    public async Task TwoSimultaneousEntrantsTriggerSeparatelyAndTheFirstCounterStopsTheSecond()
    {
        using var game = new TestGame();
        var source = PutEvolveCreature(game);
        var a = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var b = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.Services.Zones.MoveCardsTo([new ZoneMove(a, ZoneType.Battlefield, game.Alice),
            new ZoneMove(b, ZoneType.Battlefield, game.Alice)]);

        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Equal(2, game.Services.Stack.GetAll().Count());
        await game.ResolveAsync();
        Assert.Equal(1, Counters(source));
    }

    [Theory]
    [InlineData("Hardened Scales", 2, 1)]
    [InlineData("Solemnity", 0, 0)]
    public async Task OnlyCountersPlacedByEvolveProduceTheEvent(string replacement, int count, int events)
    {
        using var game = new TestGame();
        var source = PutEvolveCreature(game);
        var evolved = game.Record<CreatureEvolvedEvent>();
        CountersService.Add(source, CounterType.PlusOnePlusOne);
        Assert.Empty(evolved);
        game.Place(game.Alice, replacement);

        var before = Counters(source);
        game.Enter(game.Alice, "Colossal Dreadmaw");
        await game.ResolveAsync();
        Assert.Equal(before + count, Counters(source));
        Assert.Equal(events, evolved.Count);
    }

    private static Permanent PutEvolveCreature(TestGame game) =>
        (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Source", "", 2, 2).WithKeyword("Evolve").Build(), game.Alice));

    private static int Counters(Permanent creature) => creature.Counters.Count(CounterType.PlusOnePlusOne);
}
