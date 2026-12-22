using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class DragonEggInAGameTests(ITestOutputHelper output)
{
    internal const string Egg = "Dragon Egg";
    private const string TriggerFamily = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = SelfDeathAbilityTokenPartition.Name;

    // CR 111.3, 603.6c, 602.2.
    [Fact]
    public async Task ADyingEggLeavesAFlyingDragonThatCanPumpItself()
    {
        using var game = new TestGame();
        var egg = (Permanent)game.Place(game.Alice, Egg);
        DiesDrawProof.Kill(game, egg);
        await game.ResolveAsync();

        var dragon = Assert.Single(Dragons(game.Alice));
        Assert.Equal((2, 2), Stats(dragon));
        Assert.True(dragon.HasEffectiveKeyword("Flying"));
        Assert.True(dragon.HasSummoningSickness);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.ActivateAsync(game.Alice, Pump(dragon)));
        await game.ResolveAsync();
        Assert.Equal((3, 2), Stats(dragon));
    }

    // CR 514.2, 611.2c.
    [Fact]
    public async Task EachTokenPumpsOnlyItselfAndOnlyUntilEndOfTurn()
    {
        using var game = new TestGame();
        DiesDrawProof.Kill(game, (Permanent)game.Place(game.Alice, Egg), (Permanent)game.Place(game.Alice, Egg));
        await game.ResolveAsync();
        var dragons = Dragons(game.Alice).ToArray();
        Assert.Equal(2, dragons.Length);

        await Activate(game, game.Alice, dragons[0]);
        await Activate(game, game.Alice, dragons[0]);
        Assert.Equal((4, 2), Stats(dragons[0]));
        Assert.Equal((2, 2), Stats(dragons[1]));
        game.Place(game.Alice, "Forest", ZoneType.Library);
        await game.RunTurnAsync(game.Alice);
        Assert.Equal((2, 2), Stats(dragons[0]));
    }

    // CR 614.1a.
    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.Replacement, Partition = Partition)]
    public async Task ADoublerMakesTwoDragonsThatEachPumpThemselves()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        DiesDrawProof.Kill(game, (Permanent)game.Place(game.Alice, Egg));
        await game.ResolveAsync();
        var dragons = Dragons(game.Alice).ToArray();
        Assert.Equal(2, dragons.Length);
        await Activate(game, game.Alice, dragons[1]);
        Assert.Equal((2, 2), Stats(dragons[0]));
        Assert.Equal((3, 2), Stats(dragons[1]));
    }

    // CR 707.2: the ability is part of the token's copiable values.
    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.Copy, Partition = Partition)]
    public async Task ACopiedEggAndEveryCopyOfItsDragonKeepTheAbility()
    {
        using var game = new TestGame();
        var egg = (Permanent)game.Place(game.Alice, Egg);
        var eggCopy = Assert.Single(TokenFactory.CreateCopies(egg, game.Bob, zones: game.Services.Zones));
        DiesDrawProof.Kill(game, eggCopy);
        await game.ResolveAsync();
        var dragon = Assert.Single(Dragons(game.Bob));
        Assert.Empty(Dragons(game.Alice));

        var populated = Assert.Single(TokenFactory.CreateCopies(dragon, game.Bob, zones: game.Services.Zones));
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, bears, dragon);
        Assert.True(bears.HasEffectiveKeyword("Flying"));

        await Activate(game, game.Bob, populated);
        await Activate(game, game.Alice, bears);
        Assert.Equal((2, 2), Stats(dragon));
        Assert.Equal((3, 2), Stats(populated));
        Assert.Equal((3, 2), Stats(bears));
    }

    // CR 602.2, 603.3a, 109.5.
    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.ControlChange, Partition = Partition)]
    public async Task TheLastControllerGetsTheDragonAndOnlyItsControllerActivatesIt()
    {
        using var game = new TestGame(carol: new());
        var egg = (Permanent)game.Place(game.Alice, Egg);
        egg.ChangeController(game.Bob);
        DiesDrawProof.Kill(game, egg);
        await game.ResolveAsync();
        var dragon = Assert.Single(Dragons(game.Bob));
        Assert.Empty(Dragons(game.Alice));

        dragon.ChangeController(game.Carol);
        game.AddMana(game.Bob, "R");
        game.AddMana(game.Alice, "R");
        Assert.False(await game.ActivateAsync(game.Bob, Pump(dragon)));
        Assert.False(await game.ActivateAsync(game.Alice, Pump(dragon)));
        await Activate(game, game.Carol, dragon);
        Assert.Equal((3, 2), Stats(dragon));
    }

    // CR 400.7, 111.7, 113.7a.
    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Hand)]
    [ProvesFamily(TriggerFamily, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ADepartedDragonIsNotPumpedAndDoesNotReturn(ZoneType to)
    {
        using var game = new TestGame();
        DiesDrawProof.Kill(game, (Permanent)game.Place(game.Alice, Egg));
        await game.ResolveAsync();
        var dragon = Assert.Single(Dragons(game.Alice));
        game.AddMana(game.Alice, "R");
        Assert.True(await game.ActivateAsync(game.Alice, Pump(dragon)));
        game.Leave(dragon, to);
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        Assert.Empty(Dragons(game.Alice));
    }

    // CR 613.1f.
    [Fact]
    public async Task ADragonThatLosesItsAbilitiesHasNeitherFlyingNorThePump()
    {
        using var game = new TestGame();
        DiesDrawProof.Kill(game, (Permanent)game.Place(game.Alice, Egg));
        await game.ResolveAsync();
        var dragon = Assert.Single(Dragons(game.Alice));
        var ability = Pump(dragon);
        game.Services.Effects.Register(AbilityEffects.LoseAll(dragon));
        Assert.False(dragon.HasEffectiveKeyword("Flying"));
        game.AddMana(game.Alice, "R");
        Assert.False(await game.ActivateAsync(game.Alice, ability));
    }

    // CR 603.3b, 603.10a.
    [Fact]
    public async Task EggsOfTwoPlayersDyingAtOnceEachLeaveOneDragonInTurnOrder()
    {
        using var game = new TestGame();
        var controllers = new List<Player>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
            controllers.Add(Assert.IsType<TriggeredAbility>(added.StackObject).Controller));
        game.SetTurn(game.Alice);
        DiesDrawProof.Kill(game, (Permanent)game.Place(game.Bob, Egg), (Permanent)game.Place(game.Alice, Egg),
            (Permanent)game.Place(game.Bob, "Grizzly Bears"));
        await game.ResolveAsync();
        Assert.Equal([game.Alice, game.Bob], controllers);
        Assert.Single(Dragons(game.Alice));
        Assert.Single(Dragons(game.Bob));
    }

    // CR 614.6, 700.4.
    [Fact]
    public async Task AnExiledEggDoesNotDie()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var egg = (Permanent)game.Place(game.Alice, Egg);
        DiesDrawProof.Kill(game, egg);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, egg.Zone);
        Assert.Empty(Dragons(game.Alice));
    }

    // CR 800.4a.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(TriggerFamily, Scenario.ThreeSeats, Partition = Partition)]
    public async Task AConcessionRemovesTheWaitingAbilityAndMakesNoDragon(bool activation)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var egg = (Permanent)game.Place(game.Carol, Egg);
        DiesDrawProof.Kill(game, egg);
        if (activation)
        {
            await game.ResolveAsync();
            game.AddMana(game.Carol, "R");
            Assert.True(await game.ActivateAsync(game.Carol, Pump(Assert.Single(Dragons(game.Carol)))));
        }
        else
        {
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        }

        Assert.False(game.Services.Stack.IsEmpty);
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        Assert.True(game.Carol.HasLost);
        Assert.True(game.Services.Stack.IsEmpty);
        foreach (var seat in game.Players) Assert.Empty(Dragons(seat));
    }

    // The definitions a fork shares are immutable: activating in the fork changes only the fork.
    [Theory]
    [InlineData("waiting")]
    [InlineData("stacked")]
    [InlineData("token")]
    public async Task AForkCarriesTheTriggerAndTheTokenAbility(string at)
    {
        using var live = new TestGame(carol: new());
        live.SetTurn(live.Alice);
        DiesDrawProof.Kill(live, (Permanent)live.Place(live.Alice, Egg));
        if (at == "stacked") live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        if (at == "token") await live.ResolveAsync();

        var fork = SandboxGame.From(live.Players, new GameRandom(17), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        var you = fork.Game.Players[0];
        if (at != "token")
        {
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
            Assert.Empty(Dragons(live.Alice));
        }

        var dragon = Assert.Single(Dragons(you));
        var ability = Pump(dragon);
        Assert.Same(dragon, ability.Source);
        StartingMana.AddManaToPool(you, ManaCost.Parse("R"));
        using (fork.UncheckedDriver.Open())
        {
            Assert.True(await fork.UncheckedDriver.ActAsync(you, new PriorityAction.ActivateAbility(ability, [])));
            await fork.UncheckedDriver.PriorityRoundAsync();
        }

        Assert.Equal((3, 2), Stats(dragon));
        if (at == "token") Assert.Equal((2, 2), Stats(Assert.Single(Dragons(live.Alice))));
        else Assert.Empty(Dragons(live.Alice));
    }

    internal static async Task Activate(TestGame game, Player you, Permanent token)
    {
        game.AddMana(you, "R");
        Assert.True(await game.ActivateAsync(you, Pump(token)));
        await game.ResolveAsync();
    }

    internal static IEnumerable<Permanent> Dragons(Majik.Core.Players.Player seat) =>
        seat.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsToken && card.GetEffectiveSubtypes().Contains(CardSubtype.Dragon));

    internal static (int Power, int Toughness) Stats(Permanent card) =>
        (card.GetEffectivePower(), card.GetEffectiveToughness());

    internal static ActivatedAbility Pump(Permanent token) => Assert.Single(token.Abilities.OfType<ActivatedAbility>());
}
