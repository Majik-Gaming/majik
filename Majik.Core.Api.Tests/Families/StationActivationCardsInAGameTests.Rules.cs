using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DoneRecords;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StationActivationCardsInAGameTests
{
    private const string Hub = "Transwarp Hub";

    [Theory]
    [InlineData(2, "source leaves")]
    [InlineData(2, "counters drop")]
    [InlineData(4, "controller changes")]
    [InlineData(4, "source owner leaves")]
    [InlineData(4, "activator leaves")]
    [InlineData(4, "target leaves")]
    public async Task HubsActivationFollowsItsTargetAfterChangesToTheSource(int seats, string change)
    {
        using var game = Seats(seats);
        var ship = PutHub(game, change == "source owner leaves" ? game.Bob : game.Alice);
        ship.ChangeController(game.Alice);
        var target = (Permanent)game.Place(change == "activator leaves" ? game.Bob : game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Assert.True(BlockLegality.CanBlock(blocker, target, out _, game.Services.Effects));

        ship.Counters.Add(CounterType.Charge, 2);
        Assert.Null(UnderSymbol(ship));
        ship.Counters.Add(CounterType.Charge, 1);
        var ability = Assert.IsType<ActivatedAbility>(UnderSymbol(ship));
        Assert.False(ship.IsEffectivelyCreature());
        Assert.True(ship.HasSummoningSickness);
        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        Assert.True(ship.IsTapped);

        switch (change)
        {
            case "source leaves": game.Leave(ship, ZoneType.Exile); break;
            case "counters drop":
                ship.Counters.Remove(CounterType.Charge, 1);
                Assert.Null(UnderSymbol(ship));
                break;
            case "controller changes": ship.ChangeController(game.Bob); break;
            case "source owner leaves":
                _ = game.Game.ConcedeWhenNextChecked(game.Bob);
                break;
            case "activator leaves":
                // CR 800.4a removes an ability controlled by a departing player.
                _ = game.Game.ConcedeWhenNextChecked(game.Alice);
                break;
            case "target leaves": game.Leave(target, ZoneType.Exile); break;
        }

        await game.ResolveAsync();
        var applies = change is not ("activator leaves" or "target leaves");
        Assert.Equal(applies, game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBeBlocked));
        if (applies) Assert.False(BlockLegality.CanBlock(blocker, target, out _, game.Services.Effects));
    }

    [Fact]
    public async Task TheTapCostUsesTheShipsCurrentTypeAndController()
    {
        using var game = Seats(4);
        var ship = PutHub(game);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        ship.Counters.Add(CounterType.Charge, 3);

        game.Services.Effects.Register(TypeEffects.AddType(ship, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(ship, 3, 3));
        Assert.True(ship.IsEffectivelyCreature());
        var ability = Assert.IsType<ActivatedAbility>(UnderSymbol(ship));
        Assert.True(ship.HasSummoningSickness);
        Assert.NotNull(new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotActivate(ability));

        ship.ChangeController(game.Bob);
        game.SetTurn(game.Bob);
        ship.ClearSummoningSickness();
        Assert.NotNull(new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotActivate(ability));
        Assert.True(await game.ActivateAsync(game.Bob, ability, target));
        await game.ResolveAsync();
        Assert.True(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBeBlocked));
    }

    [Fact]
    public async Task AChargeCounterCostCanTakeAwayItsOwnActivation()
    {
        using var game = Seats(4);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var builder = CardDefinition.Artifact("Charge Cost Spacecraft", "{2}").WithSubtypes(CardSubtype.Spacecraft);
        var example = (ActivatedAbilityDef)HubDefinition().Faces[0].Abilities.OfType<StationSymbolDef>().Single().Abilities[0];
        var frame = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.RemoveCounters(CounterType.Charge, 1, "this Spacecraft")),
            example.Targets, example.Effect, example.Timing);
        builder.WithStationSymbol(3, null, frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(builder.Build(), game.Alice));
        source.Counters.Add(CounterType.Charge, 3);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.IsType<ActivatedAbility>(UnderSymbol(source)), target));
        Assert.Equal(2, source.Counters.Count(CounterType.Charge));
        Assert.Null(UnderSymbol(source));
        await game.ResolveAsync();
        Assert.True(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBeBlocked));
    }

    [Fact]
    public void TheCopyReadsItsOwnCountersAndCanLoseItsNoncreatureSymbol()
    {
        using var game = Seats(4);
        var ship = PutHub(game);
        ship.Counters.Add(CounterType.Charge, 3);
        var copy = (Permanent)game.Place(game.Bob, "Mox Sapphire");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, ship);
        Assert.Equal(0, copy.Counters.Count(CounterType.Charge));
        Assert.Null(UnderSymbol(copy));
        copy.Counters.Add(CounterType.Charge, 3);
        Assert.Same(copy, Assert.IsType<ActivatedAbility>(UnderSymbol(copy)).Source);
        var silencer = (Permanent)game.Place(game.Carol, "Glorious Anthem");
        game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(silencer, ObjectFilter.Is(CardType.Artifact)));
        Assert.Null(UnderSymbol(copy));
        Assert.Null(UnderSymbol(ship));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void RepeatedThresholdCrossingsKeepOneActivationAndTheSameListenerCount(int ships)
    {
        using var game = Seats(2);
        var sources = Enumerable.Range(0, ships).Select(_ => PutHub(game)).ToArray();
        var baseline = game.Services.Triggers.RegisteredCount;
        var effects = game.Services.Effects.EffectCount;
        for (var cycle = 0; cycle < 100; cycle++)
        {
            foreach (var ship in sources) ship.Counters.Add(CounterType.Charge, 4);
            foreach (var ship in sources) Assert.NotNull(UnderSymbol(ship));
            Assert.Equal(baseline, game.Services.Triggers.RegisteredCount);
            foreach (var ship in sources) ship.Counters.Remove(CounterType.Charge, 4);
            foreach (var ship in sources) Assert.Null(UnderSymbol(ship));
            Assert.Equal(baseline, game.Services.Triggers.RegisteredCount);
            Assert.Equal(effects, game.Services.Effects.EffectCount);
        }
    }

    [Fact(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=342386760")]
    public async Task AStackedActivationSurvivesNestedForksWithoutItsSource()
    {
        using var game = Seats(4);
        var ship = PutHub(game);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        ship.Counters.Add(CounterType.Charge, 3);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.IsType<ActivatedAbility>(UnderSymbol(ship)), target));
        game.Leave(ship, ZoneType.Exile);

        var first = Fork(game.Game);
        var second = Fork(first.Game);
        foreach (var fork in new[] { second, first })
        {
            Assert.True(fork.State.IsComplete);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            var bears = Assert.Single(fork.Game.Players[0].Zones.Battlefield.CardsView.OfType<Permanent>());
            Assert.True(fork.Game.Services.Effects.HasRestriction(bears, CombatRestriction.CannotBeBlocked));
        }
        await game.ResolveAsync();
        Assert.True(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBeBlocked));
    }

    [Fact]
    public async Task EachForkCanActivateItsOwnStationedCrusher()
    {
        using var game = Seats(4);
        var ship = (Permanent)game.Place(game.Alice, Crusher);
        ship.Counters.Add(CounterType.Charge, 8);
        game.AddMana(game.Alice, "1R");
        var first = Fork(game.Game);
        var second = Fork(first.Game);
        foreach (var fork in new[] { second, first })
        {
            var source = Assert.IsAssignableFrom<Permanent>(fork.State.CardMap[ship.InstanceId]);
            var ability = Assert.IsType<ActivatedAbility>(UnderSymbol(source));
            Assert.Same(source, ability.Source);
            using (fork.Driver.Open())
            {
                Assert.True(await fork.Driver.ActAsync(source.Controller!, new PriorityAction.ActivateAbility(ability, [])));
                await fork.Driver.PriorityRoundAsync();
            }
            Assert.Equal(3, source.GetEffectivePower());
            Assert.Equal(1, ship.GetEffectivePower());
        }
    }

    private static SandboxGame Fork(Majik.Core.Game.Game live) =>
        SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);

    private static ActivatedAbility? UnderSymbol(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().SingleOrDefault(a => a.RequiresAttachment);

    private static TestGame Seats(int count) => Table.New(deck: ["Wastes", "Wastes", "Wastes"], atLeast: count);

    // The printed Hub entry trigger is still unread. Build the other two printed paragraphs through the generator.
    private static Permanent PutHub(TestGame game, Player? owner = null)
    {
        owner ??= game.Alice;
        return (Permanent)game.Enter(owner, (Card)DefinitionBuild.Build(HubDefinition(), owner));
    }

    private static CardDefinition HubDefinition()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Hub)!;
        var printed = BuiltFingerprint.Printing(row, string.Join('\n', row.OracleText!.Split('\n').Skip(1)));
        var generated = DefinitionGenerator.Generate(printed).Card;
        Assert.NotNull(generated);
        return generated.Definition;
    }
}
