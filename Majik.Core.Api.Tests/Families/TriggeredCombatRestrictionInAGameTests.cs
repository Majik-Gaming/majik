using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using System.Text.Json;
using System.Threading.Channels;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TriggeredCombatRestrictionInAGameTests
{
    private const string Kappa = "Kappa Cannoneer";
    private const string Entry = "Whenever this creature or another artifact you control enters";
    private const string Change = "put a +1/+1 counter on this creature. It can't be blocked this turn";

    [Fact]
    public async Task AfterChangingTheSource_ItIsTheSource_NotTheEnteringArtifact()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var kappa = (Permanent)game.Place(game.Alice, Kappa);
        var other = (Permanent)game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var wall = (Permanent)game.Place(game.Bob, "Wall of Wood");

        Assert.True(await game.CastAsync(game.Alice, other));
        await game.ResolveAsync();
        Assert.Equal(1, kappa.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.False(CombatRestrictionGames.Offered(game, wall, kappa));
        Assert.True(CombatRestrictionGames.Offered(game, wall, other));
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [kappa, other], (wall, other));
        Assert.True(fought.Blocked(wall, other));
        Assert.Equal(5, fought.DealtBy(kappa, game.Bob));
        Assert.True(TriggerProductGame.Allowed(Entry, Change));
    }

    private static bool Evasion(TestGame game, Permanent card) =>
        game.Services.Effects.HasRestriction(card, CombatRestriction.CannotBeBlocked);

    private static async Task StackTriggers(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        Assert.Equal(1, game.Services.Stack.Count);
    }

    // CR 603.6a, 603.2c, 109.5, 614.1, 608.2c.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelfAndEachFriendlyArtifactTriggerOnce_EvenWhenCountersAreDoubled(bool doubled)
    {
        using var game = new TestGame();
        if (doubled) await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var kappa = (Permanent)await game.EnterAsync(game.Alice, Kappa);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        var per = doubled ? 2 : 1;
        Assert.Equal(per, kappa.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(Evasion(game, kappa));

        await game.EnterAsync(game.Bob, "Memnite");
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        var rock = game.Place(game.Alice, "Sol Ring", ZoneType.Hand);
        var bear = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(rock, ZoneType.Battlefield, game.Alice), new(bear, ZoneType.Battlefield, game.Alice)]);
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(3 * per, kappa.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // CR 400.7, 608.2h. Only the new object's own entry can put a counter on it.
    [Fact]
    public async Task AReturnedSourceGetsOnlyItsNewTrigger()
    {
        using var game = new TestGame();
        var kappa = (Permanent)game.Place(game.Alice, Kappa);
        await game.EnterAsync(game.Alice, "Sol Ring");
        await StackTriggers(game);
        ScenarioKit.Leave(game, kappa, ZoneType.Exile);
        game.MoveOntoBattlefield(game.Alice, kappa);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(1, kappa.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // CR 509.1h. Shimmer Myr enters in the window after the block.
    [Fact]
    public async Task ABlockDeclaredBeforeTheTriggerStands()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var kappa = (Permanent)game.Place(game.Alice, Kappa);
        var blocker = (Permanent)game.Place(game.Bob, "Wall of Wood");
        var myr = game.Place(game.Alice, "Shimmer Myr", ZoneType.Hand);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.AddMana(game.Alice, "CCC");
            return new PriorityAction.CastSpell(myr, []);
        });
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [kappa], (blocker, kappa));
        Assert.True(fought.Blocked(blocker, kappa));
        Assert.Equal(5, fought.DealtBy(kappa, blocker));
        Assert.Equal(0, fought.DealtBy(kappa, game.Bob));
    }

    // CR 611.2a, 611.2c, 514.2. The rule follows this object through ability loss and a change of control.
    [Fact]
    public async Task NoAbilityOrControllerIsNeededToKeepTheRestrictionUntilCleanup()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 3);
        var kappa = (Permanent)game.Place(game.Alice, Kappa);
        var wall = (Permanent)game.Place(game.Carol, "Wall of Wood");
        await game.EnterAsync(game.Alice, "Sol Ring");
        await game.ResolveAsync();
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(kappa));
        game.Services.Effects.SyncAbilityGrants();
        Assert.Empty(kappa.Abilities.OfType<TriggeredAbility>());
        Assert.False(CombatRestrictionGames.Offered(game, wall, kappa));
        kappa.ChangeController(game.Bob);
        Assert.False(CombatRestrictionGames.Offered(game, wall, kappa));
        await game.RunTurnAsync(game.Alice);
        Assert.True(CombatRestrictionGames.Offered(game, wall, kappa));
        Assert.Equal(1, kappa.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // CR 509.1a-c, 101.2. A requirement cannot override a restriction.
    [Fact]
    public async Task OnlyTheDefendingPlayerCouldBlock_AndEvenARequiredBlockIsImpossible()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var kappa = (Permanent)game.Place(game.Alice, Kappa);
        kappa.AddAbility(new KeywordAbility("MustBeBlockedByAllAble", kappa, game.Alice));
        foreach (var foe in game.Players.Skip(1)) game.Place(foe, "Hill Giant");
        await game.EnterAsync(game.Alice, "Sol Ring");
        await game.ResolveAsync();
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [kappa]);
        Assert.Empty(fought.Blocks);
        Assert.Equal(5, fought.DealtBy(kappa, game.Bob));
    }

    // CR 115.6, 603.3d, 608.2b. Pick none, lose the only target, or keep one of two.
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public async Task RecheckEachChosenBlocker(int count, bool hexproof)
    {
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Bob, "Hill Giant");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([.. new[] { first, other }.Take(count)]);
        await game.EnterAsync(game.Alice, "Markov Warlord");
        await StackTriggers(game);
        if (hexproof) game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(first, "Hexproof"));
        else if (count > 0) ScenarioKit.Leave(game, first);
        await game.ResolveAsync();
        Assert.False(game.Services.Effects.HasRestriction(first, CombatRestriction.CannotBlock));
        Assert.Equal(count == 2, game.Services.Effects.HasRestriction(other, CombatRestriction.CannotBlock));
    }

    // CR 611.2c, 400.7. Changing types is no zone change.
    [Fact]
    public async Task AnAnimatedArtifactThatStopsBeingACreatureAndAnimatesAgainStillCannotBlock()
    {
        using var game = new TestGame();
        var rock = (Permanent)game.Place(game.Bob, "Sol Ring");
        var effects = game.Services.Effects;
        var animation = TypeEffects.AddType(rock, CardType.Creature);
        effects.Register(animation);
        effects.Register(PtEffects.AnimatedBasePt(rock, 2, 2, untilEndOfTurn: false));
        game.Script(game.Alice).QueueTargets([rock]);
        var attacker = (Permanent)await game.EnterAsync(game.Alice, "Markov Warlord");
        await game.ResolveAsync();
        Assert.False(CombatRestrictionGames.Offered(game, rock, attacker));
        effects.Unregister(animation);
        Assert.False(rock.IsEffectivelyCreature());
        effects.Register(TypeEffects.AddType(rock, CardType.Creature));
        Assert.True(rock.IsEffectivelyCreature());
        Assert.False(CombatRestrictionGames.Offered(game, rock, attacker));
    }

    [Fact]
    public async Task ForkedTriggerResolvesOnlyInItsOwnGame()
    {
        using var live = new TestGame();
        var kappa = (Permanent)live.Place(live.Alice, Kappa);
        var other = await live.EnterAsync(live.Alice, "Memnite");
        await StackTriggers(live);
        var fork = SandboxGame.From(live.Game.Players, new GameRandom(80), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        var changed = (Permanent)fork.State.CardMap[kappa.InstanceId];
        Assert.True(fork.Game.Services.Effects.HasRestriction(changed, CombatRestriction.CannotBeBlocked));
        Assert.False(fork.Game.Services.Effects.HasRestriction((Permanent)fork.State.CardMap[other.InstanceId], CombatRestriction.CannotBeBlocked));
        Assert.Equal(1, changed.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.False(Evasion(live, kappa));
        Assert.Equal(0, kappa.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task ItCanBeginAKeywordGrantToo()
    {
        using var game = new TestGame();
        var frame = TriggerProductGame.Frame(Entry, "put a +1/+1 counter on this creature. It gains flying until end of turn");
        var card = CardDefinition.Creature("Fixture", "", 1, 1).WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(card.Build(), game.Alice));
        var other = (Permanent)await game.EnterAsync(game.Alice, "Memnite");
        await game.ResolveAsync();
        Assert.True(CombatAbilities.HasKeyword(source, "Flying"));
        Assert.False(CombatAbilities.HasKeyword(other, "Flying"));
    }

    [Theory]
    [InlineData("destroy target creature. It can't be blocked this turn")]
    [InlineData("target creature gets +1/+1 until end of turn. It gains flying until end of combat")]
    [InlineData("tap up to two target creatures. It can't block this turn")]
    public void ATargetNeverHandsItBackToTheEvent(string words) =>
        Assert.False(TriggerProductGame.Allowed("Whenever another creature you control enters", words));

    [Fact]
    public async Task SavingBeforeResolutionReplaysBothInstructionsOnTheSameSource()
    {
        const int seed = 80;
        static GameFacade Position() => LiveTable.Create(new Seat(Hand: ["Memnite"], Battlefield: [Kappa]), new Seat()).Facade;
        static Task<PromptDto> Next(Channel<PromptDto> from) => from.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var spell = live.Alice.Zones.Hand.GetCards().Single();
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        for (var count = 0; live.LiveStack.Top is not TriggeredAbility && count < 40; count++)
        {
            var command = prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, prompt);
            await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }
        var trigger = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var offer = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) offer = later;
        Assert.Equal(trigger.SourceObject, Assert.IsType<TriggeredAbility>(replay.LiveStack.Top).SourceObject);
        foreach (var (game, queue, current) in new[] { (live, prompts, prompt), (replay, repeated, offer) })
        {
            var passing = current;
            while (!game.LiveStack.IsEmpty)
            {
                await game.SubmitAsync(new PassPriorityCommand { PlayerId = passing.PlayerId }).WaitAsync(HangGuard.Bound);
                passing = await Next(queue);
            }
            var source = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == Kappa);
            Assert.True(game.Services.Effects.HasRestriction(source, CombatRestriction.CannotBeBlocked));
            Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }

    // CR 603.6a. The source itself is a creature, and only a friendly enchantment qualifies.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConstellationChecksTheEntrantBeforeBothInstructions(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var source = (Permanent)await game.EnterAsync(game.Alice, "Setessan Champion");
        Assert.Single(source.Abilities.OfType<TriggeredAbility>());
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.EnterAsync(game.Players[^1], "Glorious Anthem");
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        var hand = game.Alice.Zones.Hand.GetCards().Count();
        await game.EnterAsync(game.Alice, "Glorious Anthem");
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(hand + 1, game.Alice.Zones.Hand.GetCards().Count());
    }
}
