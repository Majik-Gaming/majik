using System.Collections.Immutable;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The rest of the plan's cases: what is hit, who is "an opponent" and "that player", and abilities that wait
/// while a player leaves, a copy of the game is made or the game is replayed.</summary>
public sealed partial class CreatureHitsAPlayerRulesTests
{
    private const string May = "Reconnaissance Mission";

    private static readonly ObjectFilter ACreature = ObjectFilter.Is(CardType.Creature);

    private static TriggerDef Head(bool group, TriggerPlayer to = TriggerPlayer.APlayer) =>
        group ? new TriggerDef.YourCreaturesHitAPlayer(ACreature, to) : new TriggerDef.ObjectHitsAPlayer(ACreature, to);

    private static void Watching(TestGame game, TriggerDef when, EffectDef effect) => game.Place(game.Alice,
        (Card)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Watch", "")
            .WithAbility(new TriggeredAbilityDef(when, effect)).Build(), game.Alice));

    private static Permanent[] Two(TestGame game) => [Make(game, game.Alice), Make(game, game.Alice)];

    // CR 120.1, 310.6: a battle is no player.
    [Theory]
    [InlineData(Singular)]
    [InlineData(Group)]
    public async Task HittingABattleIsNotHittingAPlayer(string name)
    {
        using var game = Seats(2);
        Watcher(game, name);
        var siege = (Battle)await game.EnterAsync(game.Alice, "Invasion of Gobakhan // Lightshield Array");
        await game.ResolveAsync();
        var defense = siege.Counters.Count(Majik.Core.Counters.CounterType.Defense);

        Assert.Equal(0, await Draws(game, game.Alice, (Make(game, game.Alice), siege)));
        Assert.Equal(defense - 1, siege.Counters.Count(Majik.Core.Counters.CounterType.Defense));
    }

    // CR 102.3: a teammate is a player and no opponent.
    [Theory]
    [InlineData(false, TriggerPlayer.APlayer, 2, 1)]
    [InlineData(false, TriggerPlayer.AnOpponent, 2, 0)]
    [InlineData(false, TriggerPlayer.AnOpponent, 1, 1)]
    [InlineData(true, TriggerPlayer.APlayer, 2, 1)]
    [InlineData(true, TriggerPlayer.AnOpponent, 2, 0)]
    [InlineData(true, TriggerPlayer.AnOpponent, 0, 0)]
    [InlineData(true, TriggerPlayer.AnOpponent, 1, 1)]
    public void ATeammateIsNoOpponent(bool group, TriggerPlayer to, int hit, int expected)
    {
        using var game = new TestGame(carol: new(), dave: new(),
            seatTeams: ImmutableDictionary.CreateRange<int, int>([new(0, 0), new(1, 1), new(2, 0), new(3, 1)]));
        Watching(game, Head(group, to), new EffectDef.Draw(QuantityDef.Of(1)));
        var dealer = Make(game, game.Alice);
        using (game.Game.EnterScope())
        using (DamageFunnel.Simultaneously())
            DamageFunnel.Deal(game.Game.PlayersAsSetUp[hit], 1, dealer, combat: true, events: game.Services.EventBus);

        Assert.Equal(expected, game.Services.Triggers.PendingCount);
    }

    // CR 510.2, 603.2c: "that player" is the one hit, once for each creature or once for the group.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task ThatPlayerIsThePlayerHit(bool group, int each)
    {
        using var game = Seats(4);
        Watching(game, Head(group), HurtThatPlayer);
        var (first, second) = (Two(game), Two(game));

        await Draws(game, game.Alice, (first[0], game.Bob), (first[1], game.Bob), (second[0], game.Carol), (second[1], game.Carol));

        Assert.Equal([20, 20 - 2 - 5 * each, 20 - 2 - 5 * each, 20], game.Players.Select(seat => seat.LifeTotal));
    }

    // CR 603.3, 800.4a: the player hit has left as the ability resolves, so nobody is dealt the damage.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThatPlayerHasLeft_AndNobodyElseIsHurt(bool group)
    {
        using var game = Seats(4);
        Watching(game, Head(group), HurtThatPlayer);

        await Draws(game, game.Alice, (Make(game, game.Alice, power: 40), game.Carol));

        Assert.True(game.Carol.HasLost);
        Assert.Equal([20, 20, 20], game.Players.Where(seat => seat != game.Carol).Select(seat => seat.LifeTotal));
        Assert.Equal(0, game.Services.Stack.Count);
    }

    private static readonly EffectDef HurtThatPlayer =
        new EffectDef.DealDamage(new Affected.TriggeringPlayer(), QuantityDef.Of(5)) { PrintedSource = "this enchantment" };

    // CR 800.4a: the abilities on the stack leave with their controller, and the others play on.
    [Theory]
    [InlineData(Singular)]
    [InlineData(Group)]
    public async Task TheirControllerLeaves_AndTheAbilitiesAreGone(string name)
    {
        using var game = Seats(4);
        Watcher(game, name);
        var stacked = 0;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            stacked = game.Services.Stack.Count;
            game.Game.ConcedeWhenNextChecked(game.Alice);
            return PriorityAction.Pass;
        });
        var two = Two(game);

        Assert.Equal(0, await Draws(game, game.Alice, (two[0], game.Bob), (two[1], game.Bob)));
        Assert.Equal(name == Singular ? 2 : 1, stacked);
        Assert.True(game.Alice.HasLost);
        Assert.Equal(0, game.Services.Stack.Count + game.Services.Triggers.PendingCount);
        Assert.Equal(3, game.Players.Count(seat => !seat.HasLost));
    }

    // CR 603.3b: their controller orders the two watchers' abilities.
    [Fact]
    public async Task TheControllerOrdersTheAbilitiesOfTwoThieves()
    {
        using var game = Seats(2);
        Watcher(game, Singular);
        Watcher(game, Singular);
        var ordered = 0;
        game.Script(game.Alice).QueueTriggerOrder(mine => { ordered = mine.Count; return [.. mine.Reverse()]; });

        Assert.Equal(2, await Draws(game, game.Alice, (Make(game, game.Alice), game.Bob)));
        Assert.Equal(2, ordered);
    }

    // CR 603.5: each hit asks for itself as it resolves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task YouMay_IsAskedForEachHit(int seats)
    {
        using var game = Seats(seats);
        Watcher(game, May);
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(true);
        var two = Two(game);

        Assert.Equal(1, await Draws(game, game.Alice, (two[0], Foe(game)), (two[1], Foe(game))));
        Assert.Equal(2, game.Script(game.Alice).YesNoAsked.Count);
    }

    // CR 603.3, 603.5: a copy of the game has the same waiting or stacked abilities and answers for itself.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AFork_CarriesTheAbilitiesAndAnswersForItself(int seats, bool stacked)
    {
        using var live = Seats(seats);
        Watcher(live, May);
        live.SetTurn(live.Alice, StepStateType.CombatDamage);
        var two = Two(live);
        using (live.Game.EnterScope())
        using (DamageFunnel.Simultaneously())
            foreach (var dealer in two)
                DamageFunnel.Deal(Foe(live), 1, dealer, combat: true, events: live.Services.EventBus);
        Assert.Equal(2, live.Services.Triggers.PendingCount);
        if (stacked)
            using (live.Game.EnterScope()) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);

        var answers = new Dictionary<Guid, ScriptedAgent>();
        var fork = SandboxGame.From(live.Players, new GameRandom(1), seat => answers[seat.Id] = new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var carried = stacked ? fork.Game.Services.Stack.GetAll().Cast<TriggeredAbility>().ToList()
            : [.. fork.Game.Services.Triggers.WaitingOrDelayed.Cast<TriggeredAbility>()];
        Assert.Equal(2, carried.Count);
        Assert.All(carried, firing => Assert.Same(fork.Game.Players[^1], firing.TriggeringPlayer));

        // The copy draws once of two, the game twice.
        var mine = answers[live.Alice.Id];
        mine.QueueYesNo(true);
        mine.QueueYesNo(false);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal((1, 0), (fork.Game.Players[0].Zones.Hand.Count, live.Alice.Zones.Hand.Count));

        live.Script(live.Alice).QueueYesNo(true);
        live.Script(live.Alice).QueueYesNo(true);
        await live.ResolveAsync();
        Assert.Equal((1, 2), (fork.Game.Players[0].Zones.Hand.Count, live.Alice.Zones.Hand.Count));
    }

    // CR 603.3: a game saved with the abilities on the stack is replayed to the same stack and goes on the same way.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplay_RestoresTheAbilitiesOnTheStack(int seats)
    {
        const int seed = 6310;
        using var stop = new CancellationTokenSource();
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscribed = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        try
        {
            await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
            var prompt = await Next(prompts);
            while (live.CurrentPhase != StepStateType.CombatDamage || live.LiveStack.Count == 0) prompt = await Answer(live, prompts, prompt);
            // Two hits: two abilities of the first watcher and one of the second, for each player hit.
            var expected = Waiting(live);
            Assert.Equal(4, expected.Count);

            var replayed = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(live.SaveSnapshot(), Position,
                facade => facade.SubscribePrompts(p => replayed.Writer.TryWrite(p)), ct: stop.Token).WaitAsync(HangGuard.Bound);
            var resumed = await Next(replayed);
            while (replayed.Reader.TryRead(out var later)) resumed = later;
            Assert.Equal(expected, Waiting(replay));

            var before = Hand(live);
            while (live.CurrentPhase != StepStateType.PostCombatMain) prompt = await Answer(live, prompts, prompt);
            while (replay.CurrentPhase != StepStateType.PostCombatMain) resumed = await Answer(replay, replayed, resumed);
            Assert.Equal(before + 4, Hand(live));
            Assert.Equal(before + 4, Hand(replay));
        }
        finally
        {
            await stop.CancelAsync();
        }

        GameFacade Position()
        {
            var mine = new Seat(Battlefield: [Singular, Group, "Memnite", "Memnite"]);
            return (seats == 2 ? LiveTable.Create(mine, new Seat())
                : LiveTable.Create(mine, new Seat(), new Seat(), new Seat())).Facade;
        }

        static int Hand(GameFacade facade) => facade.Seats[0].Zones.Hand.Count;

        static List<(Guid Source, int? Slot, Guid? Hit)> Waiting(GameFacade facade) => [.. facade.LiveStack.GetAll()
            .Cast<TriggeredAbility>().Select(a => (((Card)a.Source).InstanceId, a.ReplayTriggerSlot, a.TriggeringPlayer?.Id))];

        static Task<PromptDto> Next(Channel<PromptDto> from) => from.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> from, PromptDto prompt)
        {
            await facade.SubmitAsync(SnapshotReplayTests.NextCommand(facade, prompt) with { PlayerId = prompt.PlayerId })
                .WaitAsync(HangGuard.Bound);
            return await Next(from);
        }
    }

    // CR 603.5, 704.5b: the bot draws from a healthy library and keeps its last card for its next draw step.
    [Theory]
    [InlineData("Coastal Piracy", 2, 20, 3)]
    [InlineData("Coastal Piracy", 4, 20, 3)]
    [InlineData("Coastal Piracy", 2, 3, 2)]
    [InlineData(May, 2, 20, 3)]
    [InlineData(May, 4, 3, 2)]
    [InlineData(May, 2, 1, 0)]
    public async Task TheBotMayDraw_AndKeepsACard(string name, int seats, int library, int expected)
    {
        TestSeat Deck(int count) => new(Deck: [.. Enumerable.Repeat("Island", count)]);
        // The turn's own draw is taken before combat.
        using var game = seats == 2 ? new TestGame(alice: Deck(library + 1), bob: Deck(20))
            : new TestGame(alice: Deck(library + 1), bob: Deck(20), carol: Deck(20), dave: Deck(20));
        Watcher(game, name);
        for (var i = 0; i < 3; i++) Make(game, game.Alice, power: 2);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1)));
        var hits = game.Record<Majik.Core.Domain.DomainEvents.CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(3, hits.Count);
        Assert.Equal(library - expected, game.Alice.Zones.Library.Count);
        Assert.False(game.Alice.HasLost);
    }

    // Each card is cast from the hand in a game that refuses what is not proved, and is there as two creatures hit.
    [Theory]
    [InlineData("Black Widow, Deadly Hunter", "2B", 1, 0, "Deathtouch")]
    [InlineData("Coastal Piracy", "2UU", 2, 0)]
    [InlineData("Curiosity Crafter", "3U", 1, 0)]
    [InlineData("Jurati, Cordial Queen", "1WU", 0, 1)]
    [InlineData("Keeper of Fables", "3GG", 1, 0)]
    [InlineData(May, "2UU", 2, 0)]
    [InlineData(Singular, "4U", 1, 0)]
    [InlineData("Rooftop Bypass", "1UB", 0, 1)]
    [InlineData("Spider-Man 2099, Miguel O'Hara", "4U", 1, 0)]
    [InlineData(Group, "2UU", 1, 0)]
    [InlineData("Zeriam, Golden Wind", "3W", 0, 1)]
    public async Task ACastCard_SeesTheHitsItNames(string name, string mana, int draws, int tokens, params string[] keywords)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
                carol: seats == 4 ? new(Deck: ScenarioKit.Library) : null, dave: seats == 4 ? new(Deck: ScenarioKit.Library) : null,
                playersGame: true);
            // One attacker has every word a card of the list asks for; the other is a Human that has none of them.
            var named = CardDefinition.Creature("Fixture Marvel", "", 1, 4).WithType(CardType.Artifact)
                .WithSubtypes(CardSubtype.Griffin);
            foreach (var keyword in keywords) named = named.WithKeyword(keyword);
            var first = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(named.Build(), game.Alice));
            first.IsToken = name is not "Rooftop Bypass";
            var second = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
                CardDefinition.Creature("Fixture Bystander", "", 1, 4).WithSubtypes(CardSubtype.Human).Build(), game.Alice));
            second.IsToken = name is "Rooftop Bypass";
            first.ClearSummoningSickness();
            second.ClearSummoningSickness();
            if (name.StartsWith("Jurati", StringComparison.Ordinal)) game.Script(game.Alice).QueueTargets([first]);
            if (name.StartsWith("Spider-Man", StringComparison.Ordinal)) game.Script(game.Alice).QueueTargets([]);
            game.Script(game.Alice).QueueYesNo(true);
            game.Script(game.Alice).QueueYesNo(true);
            var card = await ScenarioKit.Cast(game, game.Alice, name, mana);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, card.Zone);
            // The upkeep's own token (Thopter Spy Network) is there before combat.
            var before = 0;
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                before = Tokens();
                return PriorityAction.Pass;
            });

            Assert.Equal(draws, await Draws(game, game.Alice, (first, Foe(game)), (second, Foe(game))));
            Assert.Equal(tokens, Tokens() - before);
            Assert.Equal(20 - (name.StartsWith("Black Widow", StringComparison.Ordinal) ? 1 : 0), game.Alice.LifeTotal);

            int Tokens() => game.Alice.Zones.Battlefield.GetCards().Count(c => c is Permanent { IsToken: true });
        }
    }

    // CR 603.4: no artifact at the upkeep, no trigger; none as it resolves, no token.
    [Theory]
    [InlineData(2, false, false, 0)]
    [InlineData(4, true, false, 1)]
    [InlineData(4, true, true, 0)]
    public async Task ThopterSpyNetwork_AsksForAnArtifactTwice(int seats, bool artifact, bool leaves, int expected)
    {
        using var game = Seats(seats);
        Watcher(game, Group);
        var held = artifact ? game.Place(game.Alice, "Sol Ring") : null;
        var stacked = 0;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            stacked = game.Services.Stack.Count;
            if (leaves) ScenarioKit.Leave(game, held!);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(artifact ? 1 : 0, stacked);
        Assert.Equal(expected, game.Alice.Zones.Battlefield.GetCards().Count(c => c is Permanent { IsToken: true }));
    }
}
