using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BaseSizeNounsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Bess, Soul Nourisher", 1)]
    [Validates("Bess, Soul Nourisher", 2)]
    public async Task BessWatchesABatchOnceAndReadsHerCountersWhenTheAttackTriggerResolves(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var bess = await Cast(game, "Bess, Soul Nourisher");
        await game.ResolveAsync();
        Assert.Equal(0, Count(bess));

        var first = Creature("First", 1, 1, 1);
        var second = Creature("Second", 1, 1, 2);
        var modular = Creature("Zero", 0, 0, 1);
        await ZoneService.PutOntoBattlefieldAsync(
            [new ZoneMove(first, ZoneType.Battlefield, game.Alice), new ZoneMove(second, ZoneType.Battlefield, game.Alice),
                new ZoneMove(modular, ZoneType.Battlefield, game.Alice)],
            ResolutionContext.For(game.Alice, null, game.Context(game.Alice), chosenTargets: null), game.Services.Zones);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Same(bess, Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll())).Source);
        await game.ResolveAsync();
        Assert.Equal(1, Count(bess));

        var zero = Creature("Another zero", 0, 0, 1);
        await game.EnterAsync(game.Alice, zero);
        await game.ResolveAsync();
        Assert.Equal(1, Count(bess));

        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        bess.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice, (bess, game.Bob));
        CountersService.Add(bess, CounterType.PlusOnePlusOne);
        second.ChangeController(game.Bob);
        await game.ResolveAsync();
        Assert.Equal((4, 4), StaticBonusProof.Stats(first));
        Assert.Equal((3, 3), StaticBonusProof.Stats(second));
        Assert.Equal((1, 1), StaticBonusProof.Stats(modular));
        Assert.Equal((3, 3), StaticBonusProof.Stats(bess));

        Permanent Creature(string name, int power, int toughness, int counters) =>
            (Permanent)game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Creature(name, "", power, toughness)
                .WithAbility(new OwnEntryCountersDef(CounterType.PlusOnePlusOne, QuantityDef.Of(counters))).Build(),
                game.Alice), ZoneType.Hand);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Duskana, the Rage Mother", 1)]
    [Validates("Duskana, the Rage Mother", 2)]
    public async Task DuskanaCountsBaseSizeAtResolutionAndKeepsTriggersThatAlreadyFired(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var oversized = (Permanent)game.Place(game.Alice, "Hill Giant");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var late = (Permanent)game.Place(game.Alice, "Glory Seeker");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var finalTwo = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        CountersService.Add(finalTwo, CounterType.PlusOnePlusOne);
        var setter = PtEffects.BecomesPt(oversized, 2, 2);
        game.Services.Effects.Register(setter);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(oversized, 2, 0));
        game.Services.Effects.Register(PtEffects.SwitchPt(oversized));
        CountersService.Add(oversized, CounterType.PlusOnePlusOne);

        var beforeDraw = game.Alice.Zones.Library.Count;
        await Cast(game, "Duskana, the Rage Mother");
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        late.ChangeController(game.Bob);
        other.ChangeController(game.Alice);
        await game.ResolveAsync();
        Assert.Equal(3, beforeDraw - game.Alice.Zones.Library.Count);
        Assert.Equal((3, 5), StaticBonusProof.Stats(oversized));

        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        foreach (var creature in new[] { oversized, bears, finalTwo }) creature.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice,
            (oversized, game.Bob), (bears, game.Bob), (finalTwo, game.Bob));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Equal(2, game.Services.Stack.GetAll().Count());
        game.Services.Effects.Unregister(setter);
        await game.ResolveAsync();
        Assert.Equal((7, 9), StaticBonusProof.Stats(oversized));
        Assert.Equal((5, 5), StaticBonusProof.Stats(bears));
        Assert.Equal((2, 2), StaticBonusProof.Stats(finalTwo));
    }

    [Fact]
    public async Task BessUsesHerLastCountersAfterBlinkAndKeepsTheResolvingGroupCurrent()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 3);
        using var scope = game.Game.EnterScope();
        var bess = await Cast(game, "Bess, Soul Nourisher");
        await game.ResolveAsync();
        CountersService.Add(bess, CounterType.PlusOnePlusOne, 2);
        var lastBess = bess.Ref;
        var first = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var second = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var survivor = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var stolen = (Permanent)game.Place(game.Carol, "Llanowar Elves");
        stolen.ChangeController(game.Alice);

        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        bess.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice, (bess, game.Bob));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Single(game.Services.Stack.GetAll());
        game.Game.Leave(game.Carol, LeaveReason.Conceded);
        Assert.True(game.Carol.HasLost);
        Assert.DoesNotContain(stolen, game.Alice.Zones.Battlefield.CardsView);
        first.MarkDamage(1);
        second.MarkDamage(1);
        game.CheckStateBasedActions();
        Assert.All(new[] { first, second }, card => Assert.Equal(ZoneType.Graveyard, card.Zone));

        game.Leave(bess, ZoneType.Exile);
        game.MoveOntoBattlefield(game.Alice, bess);
        Assert.NotEqual(lastBess, bess.Ref);
        Assert.Equal(0, Count(bess));
        await game.ResolveAsync();
        Assert.Equal((3, 3), StaticBonusProof.Stats(survivor));
        Assert.Equal((3, 3), StaticBonusProof.Stats(bess));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void BaseSizeAgreesWithTheLayerBoundaryAndIsCached(int count)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var army = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        foreach (var permanent in army) CountersService.Add(permanent, CounterType.PlusOnePlusOne);
        game.Place(game.Alice, "Kudo, King Among Bears");
        var capture = LegacyBoard.Capture(game.Game);
        var direct = LayerEngine.ComputeThrough(capture.Board, capture.Effects, Sublayer.PtSet);
        var full = LayerEngine.ComputeWithBaseSizes(capture.Board, capture.Effects);
        foreach (var permanent in army)
        {
            var boundary = direct[permanent.Ref];
            Assert.Equal((boundary.Power!.Value, boundary.Toughness!.Value), game.Services.Effects.BaseSizeOf(permanent));
            Assert.True(full.HasBaseSize(permanent.Ref, boundary.Power!.Value, boundary.Toughness!.Value));
            Assert.Equal((3, 3), StaticBonusProof.Stats(permanent));
        }
        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            foreach (var permanent in army) _ = game.Services.Effects.BaseSizeOf(permanent);
        });
        bytes.AtMost(0, "base-size reads of already observed permanents in this generation");
        if (army.FirstOrDefault() is not { } first) return;
        game.Services.Effects.Register(PtEffects.BecomesPt(first, 1, 4));
        Assert.Equal((1, 4), game.Services.Effects.BaseSizeOf(first));
        Assert.Equal((2, 5), StaticBonusProof.Stats(first));
    }

    [Fact]
    public void BaseSizeFollowsCopiesAndCharacteristicDefinitionsButIgnoresOrdinaryBonuses()
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var goyf = (Permanent)game.Place(game.Alice, "Tarmogoyf");
        var copy = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        CopyEffects.RegisterCopy(game.Services.Effects, copy, goyf);
        Assert.Equal((1, 2), game.Services.Effects.BaseSizeOf(goyf));
        Assert.Equal((1, 2), game.Services.Effects.BaseSizeOf(copy));
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        Assert.Equal((2, 3), game.Services.Effects.BaseSizeOf(copy));

        var land = (Permanent)game.Place(game.Alice, "Forest");
        Assert.Null(game.Services.Effects.BaseSizeOf(land));
        game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Creature));
        game.Services.Effects.Register(PtEffects.BecomesPt(land, 0, 0));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(land, 2, 2));
        Assert.Equal((0, 0), game.Services.Effects.BaseSizeOf(land));
        Assert.Equal((2, 2), StaticBonusProof.Stats(land));
    }

    private static int Count(Permanent source) => source.Counters.Count(CounterType.PlusOnePlusOne);

    private static async Task<Permanent> Cast(TestGame game, string name)
    {
        game.SetTurn(game.Alice);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        return (Permanent)await ScenarioKit.Cast(game, game.Alice, name, KeywordLines.Mana(row.ManaCost!));
    }
}
