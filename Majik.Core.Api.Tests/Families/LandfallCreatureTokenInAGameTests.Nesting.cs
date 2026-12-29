using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

// Project 350769385 slice 3: the Egg token's own dies trigger makes a Dragon with an activation (CR 111.3, 603.6c).
public sealed partial class LandfallCreatureTokenInAGameTests
{
    private const string Nesting = "Nesting Dragon";

    private static string NestingLine => EmbeddedCardRepository.Shared.GetByName(Nesting)!.OracleText!.Split('\n')[1];

    private static IEnumerable<Permanent> Named(Player seat, string name) => Tokens(seat).Where(t => t.Name == name);
    private static IEnumerable<Permanent> Eggs(Player seat) => Named(seat, "Dragon Egg Token");
    private static IEnumerable<Permanent> Dragons(Player seat) => Named(seat, "Dragon Token");

    private static async Task<Permanent> Lay(TestGame game, Player you)
    {
        game.Enter(you, "Forest");
        await game.ResolveAsync();
        return Eggs(you).Last();
    }

    private static async Task Die(TestGame game, params Permanent[] dying)
    {
        DiesDrawProof.Kill(game, dying);
        await game.ResolveAsync();
    }

    private static async Task Pumps(TestGame game, Player you, Permanent dragon)
    {
        Assert.Equal((2, 2), (dragon.GetEffectivePower(), dragon.GetEffectiveToughness()));
        Assert.True(dragon.HasEffectiveKeyword("Flying"));
        game.AddMana(you, "R");
        Assert.True(await game.ActivateAsync(you, Assert.Single(dragon.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal((3, 2), (dragon.GetEffectivePower(), dragon.GetEffectiveToughness()));
    }

    // CR 201.5: the line reads whole and prints back, two levels of quoting.
    [Fact]
    public void TheNestedLineReadsAndPrintsBackExactly()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Nesting)!;
        var reading = new TriggeredLineFamily().Read(row, NestingLine);
        Assert.NotNull(reading);
        Assert.StartsWith(Partition, reading.Parameters, StringComparison.Ordinal);
    }

    // An unsupported or malformed quote leaves the line unread.
    [Theory]
    [InlineData("\"When this token dies, create a 2/2 red Dragon creature token with flying and '{T}: Add {R}.'\"")]
    [InlineData("\"When this token dies, create a 2/2 red Dragon creature token with flying and 'Creatures you control get +1/+1.'\"")]
    [InlineData("\"When this token dies, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn, bravely.'\"")]
    [InlineData("'When this token dies, create a 2/2 red Dragon creature token with flying.'")]
    public void EveryOtherNestedQuoteIsNotRead(string quote)
    {
        Assert.Null(ReadToken($"with defender and {quote}"));
    }

    [Theory]
    [InlineData("\"When this token dies, create a 2/2 red Dragon creature token with flying and '{R}: Target creature gets +1/+0 until end of turn.'\"")]
    [InlineData("\"When this token dies, create a 2/2 red Dragon creature token with flying and 'When this token dies, create a 1/1 red Dragon creature token.'\"")]
    [InlineData("\"When this creature dies, create a 2/2 red Dragon creature token with flying and '{R}: This token gets +1/+0 until end of turn.'\"")]
    public void OtherNestedPermanentAbilitiesAreRead(string quote) =>
        Assert.NotNull(ReadToken($"with defender and {quote}"));

    // The line is the card's own: a family reads no words that its card does not print.
    private static LineReading? ReadToken(string rest)
    {
        var line = $"Landfall — Whenever a land you control enters, create a 0/2 red Dragon Egg creature token {rest}";
        return new TriggeredLineFamily().Read(new CardEntity { Name = Nesting, TypeLine = "Creature — Dragon", OracleText = line }, line);
    }

    // CR 702.3b: a defending token with no ability in quotes.
    [Fact]
    public async Task APlainDefendingTokenCannotAttack()
    {
        using var game = new TestGame();
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(
            "Landfall — Whenever a land you control enters, create a 0/3 white Wall creature token with defender.",
            new CardEntity { Name = "Wall witness", TypeLine = "Creature" }, out _);
        Assert.Equal(Partition, TriggeredLineFamily.ProofOf(frame!)?.Name);
        var witness = CardDefinition.Creature("Wall witness", "", 0, 2).WithAbility(frame!).Build();
        game.Place(game.Alice, DefinitionBuild.Build(witness, game.Alice));
        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        var wall = Assert.Single(Tokens(game.Alice));
        wall.HasSummoningSickness = false;
        Assert.True(wall.HasEffectiveKeyword("Defender"));
        Assert.False(BlockLegality.CanAttack(wall, out _));
    }

    // CR 111.3, 702.3b.
    [Fact]
    public async Task LandfallMakesADefendingEggThatCannotAttack()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Nesting);
        var egg = await Lay(game, game.Alice);
        Assert.Equal((0, 2), (egg.GetEffectivePower(), egg.GetEffectiveToughness()));
        Assert.Equal([ManaColor.Red], egg.GetEffectiveColors());
        Assert.Equal([CardSubtype.Dragon, CardSubtype.Egg], egg.GetEffectiveSubtypes().Order());
        Assert.True(egg.HasEffectiveKeyword("Defender"));
        Assert.False(egg.HasEffectiveKeyword("Flying"));
        egg.HasSummoningSickness = false;
        Assert.False(BlockLegality.CanAttack(egg, out _));
    }

    // CR 603.6c, 602.2.
    [Fact]
    public async Task AnEggThatDiesLeavesADragonThatCanPumpItself()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Nesting);
        await Die(game, await Lay(game, game.Alice));
        var dragon = Assert.Single(Dragons(game.Alice));
        Assert.Empty(Eggs(game.Alice));
        await Pumps(game, game.Alice, dragon);
    }

    // CR 603.10a.
    [Fact]
    public async Task TheEggStillTriggersWhenNestingDragonDiesWithIt()
    {
        using var game = new TestGame();
        var nest = (Permanent)game.Place(game.Alice, Nesting);
        var egg = await Lay(game, game.Alice);
        await Die(game, nest, egg);
        Assert.Single(Dragons(game.Alice));
    }

    // CR 700.4.
    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    public async Task AnEggThatDoesNotDieLeavesNoDragon(ZoneType to)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Nesting);
        var egg = await Lay(game, game.Alice);
        game.Leave(egg, to);
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        Assert.Empty(Dragons(game.Alice));
    }

    // CR 614.1a: the doubler applies at each level.
    [Fact]
    public async Task ADoublerGivesTwoEggsAndTwoDragonsForEachEgg()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Place(game.Alice, Nesting);
        await Lay(game, game.Alice);
        var eggs = Eggs(game.Alice).ToArray();
        Assert.Equal(2, eggs.Length);
        await Die(game, eggs);
        Assert.Equal(4, Dragons(game.Alice).Count());
    }

    // CR 707.2.
    [Fact]
    public async Task ACopyOfTheEggUnderAnotherPlayerMakesThatPlayerADragon()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Nesting);
        var egg = await Lay(game, game.Alice);
        var copy = Assert.Single(TokenFactory.CreateCopies(egg, game.Bob, zones: game.Services.Zones));
        await Die(game, copy);
        Assert.Single(Dragons(game.Bob));
        Assert.Empty(Dragons(game.Alice));
    }

    // CR 603.3a.
    [Fact]
    public async Task TheLastControllerOfTheEggGetsTheDragonAfterNestingDragonLeft()
    {
        using var game = new TestGame(carol: new());
        var nest = (Permanent)game.Place(game.Alice, Nesting);
        var egg = await Lay(game, game.Alice);
        game.Leave(nest, ZoneType.Exile);
        egg.ChangeController(game.Carol);
        await Die(game, egg);
        var dragon = Assert.Single(Dragons(game.Carol));
        Assert.Empty(Dragons(game.Alice));
        await Pumps(game, game.Carol, dragon);
    }

    // CR 800.4a.
    [Fact]
    public async Task AConcessionOfTheEggsControllerAtFourSeatsMakesNoDragon()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var dave = game.Players[3];
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Nesting);
        var egg = await Lay(game, game.Alice);
        egg.ChangeController(dave);
        DiesDrawProof.Kill(game, egg);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.False(game.Services.Stack.IsEmpty);
        _ = game.Game.ConcedeWhenNextChecked(dave);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        foreach (var seat in game.Players) Assert.Empty(Dragons(seat));
    }

    // A fork carries the inner trigger waiting; the live game is unchanged.
    [Fact]
    public async Task AForkCarriesTheEggsWaitingTrigger()
    {
        using var live = new TestGame();
        live.SetTurn(live.Alice);
        live.Place(live.Alice, Nesting);
        DiesDrawProof.Kill(live, await Lay(live, live.Alice));
        var fork = SandboxGame.From(live.Players, new GameRandom(17), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        var you = fork.Game.Players[0];
        Assert.Single(Dragons(you).Single().Abilities.OfType<ActivatedAbility>());
        Assert.Empty(Dragons(live.Alice));
    }

    // CR 111.3, 603.6c: a saved game replays both levels to the same board.
    [Fact]
    public async Task ASavedGameReplaysTheEggAndItsDragon()
    {
        const int seed = 350769385;
        static GameFacade Table() => LiveTable.Create(
            new Seat(Hand: ["Forest", "Shock"], Battlefield: [Nesting, "Mountain", "Mountain"]), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var forest = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Forest");
        var shock = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Shock");
        var question = await Next(prompts);
        var played = false;
        while (!Dragons(live.Alice).Any())
        {
            var egg = Eggs(live.Alice).FirstOrDefault();
            var command = !played && question.LegalActions?.PlayableLandIds.Contains(forest.InstanceId) == true
                    ? new PlayLandCommand(forest.InstanceId)
                : egg is not null && live.LiveStack.IsEmpty && question.LegalActions?.CastableCardIds.Contains(shock.InstanceId) == true
                    ? LiveTable.Cast(shock)
                : question.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([egg!.InstanceId])
                : question.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, question);
            if (command is PlayLandCommand) played = true;
            question = await Answer(live, prompts, question, command);
        }
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(question.ExpectedKinds, restored.ExpectedKinds);
        Assert.Single(Dragons(replay.Alice));
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
