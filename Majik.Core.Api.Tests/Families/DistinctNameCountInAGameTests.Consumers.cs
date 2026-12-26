using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DistinctNameCountInAGameTests
{
    // CR 614.12 and 608.2h: a replacement reads the pre-entry board, then the trigger
    // asks for a fresh count after the simultaneous entries and the response.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntryCountersUseThePreEntryBoardAndLifeUsesTheResolutionBoard(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Island");
        var forest = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var swamp = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var count = Assert.IsType<Majik.Core.Layers.Quantity.DistinctOf>(CountNoun.Read(DistinctLands, plural: true, asItResolves: true));
        var definition = CardDefinition.Creature("Entry count fixture", "{2}", 2, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),
                new EffectDef.GainLife(new QuantityDef.InView(count)))).Build();
        var creature = (Creature)DefinitionBuild.Build(definition, game.Alice);
        game.Place(game.Alice, creature, ZoneType.Hand);
        game.Services.Replacements.Register(new EntersWithCountersReplacement(creature, _ => CounterType.PlusOnePlusOne,
            intent => LiveDefinition.Evaluate(count, new(creature, intent.Controller, game.Services.Effects))));

        game.Services.Zones.MoveCardsTo([new(forest, ZoneType.Battlefield, game.Alice),
            new(creature, ZoneType.Battlefield, game.Alice), new(swamp, ZoneType.Battlefield, game.Alice)]);
        Assert.Equal(1, creature.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(3, LiveDefinition.Evaluate(count, new(creature, game.Alice, game.Services.Effects)));

        var life = game.Alice.LifeTotal;
        game.Leave((Permanent)forest, ZoneType.Exile);
        game.Leave(creature, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(life + 2, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFreeCastLimitReadsTheNamesWhenItResolves(int seats)
    {
        using var game = Seats(seats);
        var island = (Permanent)game.Place(game.Alice, "Island");
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var mountain = (Permanent)game.Place(game.Bob, "Mountain");
        mountain.ChangeController(game.Alice);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var divination = game.Place(game.Alice, "Divination", ZoneType.Hand);
        var count = CountNoun.Read(DistinctLands, plural: true, asItResolves: true)!;
        var definition = CardDefinition.Instant("Cast limit fixture", "{0}")
            .Spell(_ => { }, new EffectDef.CastFromHandForFree(new QuantityDef.InView(count))).Build();
        var spell = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);

        Assert.True(await game.CastAsync(game.Alice, spell));
        CopyEffects.RegisterCopy(game.Services.Effects, forest, island);
        game.Script(game.Alice).QueueFromHand(options =>
        {
            var offered = Assert.Single(options);
            Assert.Same(bears, offered);
            if (seats == 4)
            {
                game.Game.Leave(game.Bob, LeaveReason.Conceded);
                // CR 608.2h: the limit was already fixed for this instruction.
                Assert.Equal(1, LiveDefinition.Evaluate(count, new(null, game.Alice, game.Services.Effects)));
            }
            return offered;
        });
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.Equal(ZoneType.Hand, divination.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ThePrintedLifeGainReadsNamesAfterAResponse(int seats, bool copy)
    {
        using var game = Seats(seats);
        var chapel = EmbeddedCardRepository.Shared.GetByName("Christine Chapel, Combat Medic")!;
        var printed = Assert.Single(PrintedLines.Of(chapel), line => line.Number == 1);
        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(chapel, printed));
        var ability = Assert.IsType<TriggeredAbilityDef>(TriggeredLineFamily.Frame(reading));
        var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
        var instruction = Assert.IsType<DistinctLandLifeGainEffectGame>(words.Own);
        var definition = CardDefinition.Creature("Life gain fixture", "{2}", 2, 2).WithAbility(ability).Build();
        var source = (Creature)DefinitionBuild.Build(definition, game.Alice);
        game.Place(game.Alice, "Forest");
        instruction.Arrange(game, game.Alice, words, () => source);
        var lands = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().ToArray();
        var plains = Assert.Single(lands, card => card.Name == "Plains");
        var island = Assert.Single(lands, card => card.Name == "Island");
        var life = game.Alice.LifeTotal;

        game.Enter(game.Alice, source);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        if (copy)
        {
            CopyEffects.RegisterCopy(game.Services.Effects, plains, island);
        }
        else
        {
            await ScenarioKit.Cast(game, game.Bob, "Boomerang", "UU", plains);
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Bob));
            Assert.Equal(ZoneType.Hand, plains.Zone);
        }

        var before = Snapshot.Of(game);
        await game.ResolveAsync();

        instruction.Check(game, game.Alice, words, [], before, Snapshot.Of(game), 1);
        Assert.Equal(life + 2, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData("Awakened Amalgam", "heuristic", 2)]
    [InlineData("Awakened Amalgam", "mcts", 4)]
    [InlineData("The Traveler", "heuristic", 4)]
    [InlineData("The Traveler", "mcts", 2)]
    public async Task ACombatBotDealsDamageUsingTheChangedCount(string name, string strategy, int seats)
    {
        using var game = Seats(seats);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, strategy));
        var island = (Permanent)game.Place(game.Alice, "Island");
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Mountain");
        var watcher = (Creature)game.Place(game.Alice, name);
        watcher.ClearSummoningSickness();
        CopyEffects.RegisterCopy(game.Services.Effects, forest, island);
        var damage = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, Assert.Single(damage, hit => ReferenceEquals(hit.Source, watcher)).Amount);
    }
}
