using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Activated destroy and exile where the rules are easy to get wrong (CR 602.2b, 601.2h, 608.2b, 702.12b,
/// 903.9a), with the bot's answer, an activation taken back, and a saved and a copied game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("illegal and indestructible targets, a commander, the bot, a copied and a replayed game")]
public sealed class TargetedRemovalActivationAdversarialTests
{
    private const int Seed = 348809445;

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static ActivatedAbility Only(Permanent source) => source.Abilities.OfType<ActivatedAbility>().Single();

    [Theory]
    [InlineData("Royal Assassin")]
    [InlineData("Attrition")]
    [InlineData("Kami of Ancient Law")]
    [InlineData("Lawbringer")]
    [InlineData("Visara the Dreadful")]
    [InlineData("Seal of Doom")]
    public void TheCardIsPlayable(string name) =>
        CardImplementation.RefusalOf(name)?.Reason.Should().BeNull($"{name} has every printed line run and proved");

    // CR 608.2b: the target is checked again as the ability resolves.
    [Fact]
    public async Task ATargetThatUntappedInResponse_IsNotDestroyed()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var assassin = Put(game, game.Alice, "Royal Assassin");
        var giant = Put(game, game.Bob, "Hill Giant");
        giant.Tap();
        (await game.ActivateAsync(game.Alice, Only(assassin), giant)).Should().BeTrue();
        giant.Untap();
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Battlefield);
        assassin.IsTapped.Should().BeTrue("the cost stays paid");
    }

    // CR 702.12b: an indestructible permanent may be targeted and is not destroyed; it is exiled.
    [Theory]
    [InlineData("Visara the Dreadful", "Darksteel Myr", "", ZoneType.Battlefield)]
    public async Task Indestructible_IsExiledButNotDestroyed(string name, string victim, string mana, ZoneType after)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = Put(game, game.Alice, name);
        var myr = Put(game, game.Bob, victim);
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, Only(source), myr)).Should().BeTrue();
        await game.ResolveAsync();

        myr.Zone.Should().Be(after);
    }

    // CR 702.12b: exiling is not destroying.
    [Fact]
    public async Task AnIndestructibleAttacker_IsExiled()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        var kirtar = Put(game, game.Alice, "Lieutenant Kirtar");
        var myr = Put(game, game.Bob, "Darksteel Myr");
        using (game.Game.EnterScope()) LiveAttack.Declare(game.Bob, game.Alice, (Creature)myr);
        game.AddMana(game.Alice, "1W");
        (await game.ActivateAsync(game.Alice, Only(kirtar), myr)).Should().BeTrue();
        await game.ResolveAsync();

        myr.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 601.2c, 601.2h, 608.2b: the target is chosen first, so the only legal target may be what the cost sacrifices.
    [Fact]
    public async Task TheCostMaySacrificeTheOnlyLegalTarget_AndTheAbilityDoesNothing()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var attrition = Put(game, game.Alice, "Attrition");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "B");
        (await game.ActivateAsync(game.Alice, Only(attrition), bears)).Should().BeTrue("it was legal when chosen");

        bears.Zone.Should().Be(ZoneType.Graveyard, "the cost took it");
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // CR 602.2b, 601.2c: with nothing to target the ability is not activated and nothing is paid.
    [Fact]
    public async Task WithNoLegalTarget_NothingIsPaid()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var seal = Put(game, game.Alice, "Seal of Doom");
        Put(game, game.Bob, "Walking Corpse");
        (await game.ActivateAsync(game.Alice, Only(seal))).Should().BeFalse("the only creature is black");

        seal.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 903.9a: a commander that was destroyed or exiled may go to the command zone.
    [Theory]
    [InlineData("Visara the Dreadful", "", ZoneType.Graveyard, true)]
    [InlineData("Visara the Dreadful", "", ZoneType.Graveyard, false)]
    [InlineData("Lawbringer", "", ZoneType.Exile, true)]
    [InlineData("Lawbringer", "", ZoneType.Exile, false)]
    public async Task ARemovedCommander_MayGoToTheCommandZone(string name, string mana, ZoneType to, bool moves)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]),
            new TestSeat(Deck: ScenarioKit.Library, Commanders: [name == "Lawbringer" ? "Krenko, Mob Boss" : "Isamaru, Hound of Konda"]), format: GameFormat.Commander);
        game.SetTurn(game.Alice);
        var commander = (Card)game.Bob.Zones.Command.GetCards().Single();
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Battlefield, game.Bob);
        var source = Put(game, game.Alice, name);
        game.Script(game.Bob).QueueYesNo(moves);
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, Only(source), commander)).Should().BeTrue();
        await game.ResolveAsync();

        commander.Zone.Should().Be(moves ? ZoneType.Command : to);
    }

    // The bot answers the target choice with a permanent the words name, and another player's where there is one.
    [Theory]
    [InlineData("heuristic")]
    public async Task TheBotChoosesAnOpponentsPermanent(string strategy)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var assassin = Put(game, game.Alice, "Royal Assassin");
        var own = Put(game, game.Alice, "Grizzly Bears");
        own.Tap();
        var theirs = Put(game, game.Bob, "Hill Giant");
        theirs.Tap();
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: strategy, RandomSeed: Seed)));
        (await game.ActivateAsync(game.Alice, Only(assassin)).WaitAsync(HangGuard.Bound)).Should().BeTrue();
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        own.Zone.Should().Be(ZoneType.Battlefield);
    }

    // A copy of the game, which is what the bot searches in, can activate the ability on its own objects and shares
    // nothing with the live game. No activation already on the stack is carried into a copy (StackCopyReason).
    [Fact]
    public async Task ACopiedGame_ActivatesAndResolvesTheAbilityOnItsOwnTarget()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var assassin = Put(game, game.Alice, "Royal Assassin");
        var giant = Put(game, game.Bob, "Hill Giant");
        giant.Tap();

        var agent = new ScriptedAgent { PlainAnswers = true };
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => agent,
            liveStack: game.Services.Stack, liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        var players = fork.State.Players;
        var theirs = On(players[0], "Royal Assassin");
        var target = On(players[1], "Hill Giant");
        using (fork.Driver.Open())
        {
            agent.QueueTargets([target]);
            (await fork.Driver.ActAsync(players[0], new PriorityAction.ActivateAbility(Only(theirs), []))).Should().BeTrue();
            await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        }

        players[1].Zones.Graveyard.GetCards().Select(c => c.Name).Should().Equal("Hill Giant");
        giant.Zone.Should().Be(ZoneType.Battlefield, "the copy shares nothing with the live game");
        (await game.ActivateAsync(game.Alice, Only(assassin), giant)).Should().BeTrue();
        await game.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static GameFacade Position() => LiveTable.Create(new Seat(Battlefield: ["Attrition", "Swamp", "Llanowar Elves"]),
        new Seat(Battlefield: ["Hill Giant", "Grizzly Bears"])).Facade;

    private static Permanent On(Player player, string name) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == name);

    // CR 601.2c, 734.1: an activation taken back at its target prompt leaves nothing paid and can be made again. The log
    // saved at the prompt, and with the ability on the stack, is played again to the same offer and the same removal.
    [Fact]
    public async Task TakenBackAtTheTargetPrompt_ThenSavedAndPlayedAgain()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var attrition = On(live.Alice, "Attrition");

        var prompt = await Next(prompts);
        while (!(prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.ActivatableAbilities
                     .Any(a => a.PermanentInstanceId == attrition.InstanceId) == true))
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        var offer = prompt.LegalActions!.ActivatableAbilities.Single(a => a.PermanentInstanceId == attrition.InstanceId);
        var activate = new ActivateAbilityCommand(attrition.InstanceId, offer.AbilityId);
        var asked = await Answer(live, prompts, prompt, activate);
        asked.ExpectedKinds.Should().Contain(nameof(ChooseTargetsCommand));

        var back = await Answer(live, prompts, asked, new CancelCastCommand());
        live.LiveStack.IsEmpty.Should().BeTrue("the activation was taken back");
        On(live.Alice, "Llanowar Elves").Zone.Should().Be(ZoneType.Battlefield);
        On(live.Alice, "Swamp").IsTapped.Should().BeFalse();

        asked = await Answer(live, prompts, back, activate);
        var atThePrompt = Save(live);
        var stacked = await Announce(live, prompts, asked);
        var onTheStack = Save(live);
        var expected = await Resolve(live, prompts, stacked);

        foreach (var (snapshot, announced) in new[] { (atThePrompt, false), (onTheStack, true) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var again = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(p => again.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var restored = await Next(again);
            while (again.Reader.TryRead(out var later)) restored = later;
            if (!announced) restored = await Announce(replay, again, restored);
            replay.LiveStack.Count.Should().Be(1);
            (await Resolve(replay, again, restored)).Should().Be(expected);
        }
    }

    private static async Task<PromptDto> Announce(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([On(game.Bob, "Hill Giant").InstanceId])
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(game, prompt));
        return prompt;
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (!game.LiveStack.IsEmpty) prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());

        game.Alice.Zones.Graveyard.GetCards().Select(c => c.Name).Should().Equal("Llanowar Elves");
        game.Bob.Zones.Graveyard.GetCards().Select(c => c.Name).Should().Equal("Hill Giant");
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
