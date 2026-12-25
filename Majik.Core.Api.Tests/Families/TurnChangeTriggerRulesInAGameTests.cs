using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What happens around an until-end-of-turn change made by a trigger: control changes, a strike gained between the
/// two damage steps, further combats, a copy of the game and a save.</summary>
[OwnCardRows("control changes, a strike gained between the damage steps, further combats, forks and saves around the change, which WholeCards does not play")]
public sealed class TurnChangeTriggerRulesInAGameTests
{
    private const string Heritage = "Duelist's Heritage";
    private const int Seed = 7043;

    private static TestGame Table(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var game = new TestGame();
        foreach (var player in game.Players)
            for (var i = 0; i < 8; i++) game.Place(player, "Forest", ZoneType.Library);
        return game;
    }

    private static Card Recruit(Player owner, params CardSubtype[] subtypes)
    {
        var definition = CardDefinition.Creature("Fixture Recruit", "", 1, 4);
        if (subtypes.Length > 0) definition.WithSubtypes(subtypes);
        return (Card)DefinitionBuild.Build(definition.Build(), owner);
    }

    private static Permanent Grunt(TestGame game, Player owner, params CardSubtype[] subtypes)
    {
        var grunt = TurnChangeWords.Put(game, owner, subtypes);
        grunt.ClearSummoningSickness();
        return grunt;
    }

    private static Permanent Listener(TestGame game, Player owner, string head)
    {
        var card = CardDefinition.Artifact("Listener", "").WithAbility(TriggerProductGame.Frame(head, "draw a card")).Build();
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(card, owner));
    }

    // CR 400.7, 608.2h: "that creature" is the object, whoever controls it, before the ability resolves or after.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task ThatCreature_UnderAnotherPlayer_IsStillChanged(int seats, bool beforeItResolves)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Ogre Battledriver");
        var entrant = (Permanent)game.Enter(game.Alice, Recruit(game.Alice));

        if (beforeItResolves) using (game.Game.EnterScope()) entrant.ChangeController(game.Players[^1]);
        await game.ResolveAsync();
        if (!beforeItResolves) using (game.Game.EnterScope()) entrant.ChangeController(game.Players[^1]);

        Assert.Same(game.Players[^1], entrant.Controller);
        Assert.Equal(3, entrant.GetEffectivePower());
        Assert.True(CombatAbilities.HasKeyword(entrant, "Haste"));
    }

    // CR 611.2c: a creature of the group that changes controller keeps the change, and one gained later does not get it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheGroup_IsFixed_WhenControlChangesLater(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Goldnight Commander");
        var mine = Grunt(game, game.Alice);
        var theirs = Grunt(game, game.Bob);
        game.Enter(game.Alice, Recruit(game.Alice));
        await game.ResolveAsync();

        using (game.Game.EnterScope())
        {
            mine.ChangeController(game.Bob);
            theirs.ChangeController(game.Alice);
        }

        Assert.Equal((2, 1), (mine.GetEffectivePower(), theirs.GetEffectivePower()));
    }

    // CR 514.2: the damage and the change end together, so the smaller creature lives; the player's next turn, an extra
    // one, starts without the change.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DamageAndTheChange_EndTogether_AndAnExtraTurnStartsWithoutIt(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Goldnight Commander");
        var grunt = Grunt(game, game.Alice);
        game.SetTurn(game.Alice);
        game.Enter(game.Alice, Recruit(game.Alice));
        await game.ResolveAsync();
        using (game.Game.EnterScope()) grunt.MarkDamage(4);
        Assert.Equal((2, 5), (grunt.GetEffectivePower(), grunt.GetEffectiveToughness()));

        await game.RunTurnAsync(game.Alice);
        Assert.Equal((ZoneType.Battlefield, 1, 4), (grunt.Zone, grunt.GetEffectivePower(), grunt.GetEffectiveToughness()));

        var powers = new HashSet<int>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ => { powers.Add(grunt.GetEffectivePower()); return PriorityAction.Pass; });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal([1], powers);
        Assert.Equal(ZoneType.Battlefield, grunt.Zone);
    }

    // CR 704.5g: -1/-1 kills a creature whose damage now reaches its toughness.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASmallerToughness_KillsADamagedCreature(int seats)
    {
        using var game = Table(seats);
        var grunt = Grunt(game, game.Bob);
        using (game.Game.EnterScope()) grunt.MarkDamage(3);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([grunt]);
        game.Enter(game.Alice, "Fourth Bridge Prowler");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, grunt.Zone);
    }

    // CR 510.4, 702.4c-d, 702.7c: what a creature gains between the two damage steps. Double strike lets one that already
    // struck first strike again; first strike takes nothing from one that has not struck.
    [Theory]
    [InlineData("Resolute Blademaster", 2, 2, 1)]
    [InlineData("Resolute Blademaster", 4, 2, 1)]
    [InlineData("Highland Berserker", 2, 1, 1)]
    [InlineData("Highland Berserker", 4, 1, 1)]
    public async Task AStrikeGainedAfterFirstStrikeDamage(string card, int seats, int byFirst, int byPlain)
    {
        using var game = Table(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        game.Place(alice, card);
        var first = Grunt(game, alice, CardSubtype.Ally);
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(first, "First strike"));
        var plain = Grunt(game, alice, CardSubtype.Ally);
        var dealt = new Dictionary<Guid, int> { [first.InstanceId] = 0, [plain.InstanceId] = 0 };
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(e => dealt[e.Source.InstanceId]++);
        game.SetTurn(alice);
        for (var i = 0; i < 4; i++) game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(first, bob), new AttackerDeclaration(plain, bob)]));
        var entered = false;
        game.Script(alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.Equal((1, 0), (dealt[first.InstanceId], dealt[plain.InstanceId]));
            game.Enter(alice, Recruit(alice, CardSubtype.Ally));
            entered = true;
            return PriorityAction.Pass;
        });
        var life = bob.LifeTotal;

        await game.RunTurnAsync(alice);

        Assert.True(entered);
        Assert.Equal((byFirst, byPlain), (dealt[first.InstanceId], dealt[plain.InstanceId]));
        Assert.Equal(life - byFirst - byPlain, bob.LifeTotal);
    }

    // CR 508.4: creatures put onto the battlefield attacking make no second event. CR 500.8: a further combat does.
    [Theory]
    [InlineData("Hanweir Garrison", 2, 1)]
    [InlineData("Hanweir Garrison", 4, 1)]
    [InlineData("Combat Celebrant", 2, 2)]
    [InlineData("Combat Celebrant", 4, 2)]
    public async Task AnyPlayersAttack_IsOneEventForEachDeclaration(string attacker, int seats, int events)
    {
        using var game = Table(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        Listener(game, alice, "Whenever one or more creatures attack");
        var lead = (Permanent)game.Place(bob, attacker);
        lead.ClearSummoningSickness();
        var other = Grunt(game, bob);
        var foe = game.Players[^1] == bob ? alice : game.Players[^1];
        var drew = 0;
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => drew += e.Player == alice ? 1 : 0);
        game.SetTurn(bob);
        game.Script(bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(lead, foe), new AttackerDeclaration(other, alice)]));
        game.Script(bob).QueueYesNo(true);
        if (events == 2) game.Script(bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(other, alice)]));

        await game.RunTurnAsync(bob);

        Assert.Equal(events, drew);
    }

    // CR 508.8: no attackers, no event.
    [Fact]
    public async Task NoAttackers_NoEvent()
    {
        using var game = Table(4);
        Listener(game, game.Alice, "Whenever one or more creatures attack");
        var drew = 0;
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => drew += e.Player == game.Alice ? 1 : 0);
        Grunt(game, game.Bob);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([]));
        await game.RunTurnAsync(game.Bob);
        Assert.Equal(0, drew);
    }

    private static IPlayerAgent Bot(Player player, bool live) => live
        ? new BotPlayerAgent(player, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();

    // CR 506.2, 508.5: an attack on the bot's planeswalker is an attack on the bot.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ABot_HelpsNoAttackOnItsPlaneswalker(int seats, bool live)
    {
        using var game = Table(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        game.Place(alice, Heritage);
        var walker = (Permanent)game.Place(alice, "Jace Beleren");
        using (game.Game.EnterScope()) walker.Counters.Add(CounterType.Loyalty, 5);
        var before = walker.GetEffectiveLoyalty();
        game.SetAgent(alice, Bot(alice, live));
        game.SetTurn(bob);
        game.Script(bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(Grunt(game, bob), walker)]));

        await game.RunTurnAsync(bob);

        Assert.Equal(before - 1, walker.GetEffectiveLoyalty());
    }

    // A +3/-3 kills a creature of toughness 3 or less: a bot kills another player's with it, and none of its own.
    [Theory]
    [InlineData(2, false, true)]
    [InlineData(4, false, true)]
    [InlineData(2, true, true)]
    [InlineData(4, true, true)]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    public async Task ABot_KillsNoCreatureOfItsOwnWithThorntoothWitch(int seats, bool live, bool foeHasOne)
    {
        using var game = Table(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        game.Place(alice, "Thorntooth Witch");
        var fragile = (Permanent)game.Place(alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Brute", "", 5, 3).Build(), alice));
        var theirs = foeHasOne ? (Permanent)game.Place(bob, "Goblin Piker") : null;
        game.SetAgent(alice, Bot(alice, live));
        game.SetTurn(alice);
        var treefolk = game.Place(alice, "Ironroot Treefolk", ZoneType.Hand);
        game.AddMana(alice, "4G");
        Assert.True(await game.CastAsync(alice, treefolk));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, fragile.Zone);
        if (theirs is not null) Assert.Equal(ZoneType.Graveyard, theirs.Zone);
    }

    private static SandboxGame Fork(IReadOnlyList<Player> players, Majik.Core.Game.GameServices services) =>
        SandboxGame.From(players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            services.Stack, services.TurnState, services.Cards);

    // The firing on the stack, and the change once made, are in a copy of the game and in a copy of that copy.
    [Theory]
    [InlineData("Ogre Battledriver", 2, 3, 1)]
    [InlineData("Ogre Battledriver", 4, 3, 1)]
    [InlineData("Goldnight Commander", 2, 2, 2)]
    [InlineData("Goldnight Commander", 4, 2, 2)]
    public async Task AFork_HasTheFiringAndTheChange(string card, int seats, int entrantPower, int otherPower)
    {
        using var game = Table(seats);
        var alice = game.Alice;
        game.Place(alice, card);
        var other = Grunt(game, alice);
        var entrant = (Permanent)game.Enter(alice, Recruit(alice));
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(alice);
        Assert.Equal(1, game.Services.Stack.Count);

        var first = Fork(game.Players, game.Services);
        var second = Fork(first.State.Players, first.Game.Services);
        foreach (var fork in new[] { second, first })
        {
            Assert.Equal(1, fork.Game.Services.Stack.Count);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            Check(fork);
        }
        Assert.Equal((1, 1), (entrant.GetEffectivePower(), other.GetEffectivePower()));

        await game.ResolveAsync();
        var after = Fork(game.Players, game.Services);
        Check(after);
        Check(Fork(after.State.Players, after.Game.Services));

        void Check(SandboxGame fork)
        {
            Permanent In(Permanent original) => fork.State.Players.SelectMany(p => p.Zones.Battlefield.GetCards())
                .OfType<Permanent>().Single(c => c.InstanceId == original.InstanceId);
            Assert.Equal((entrantPower, otherPower), (In(entrant).GetEffectivePower(), In(other).GetEffectivePower()));
        }
    }

    // A save with the ability on the stack, and one after it resolved, replay to the same combat.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ASave_AtTheTriggerOrAfterIt_ReplaysTheSame(int seats, bool resolved)
    {
        GameFacade Build()
        {
            var alice = new Seat(Battlefield: ["Grizzly Bears", "Goblin Piker"]);
            var bob = new Seat(Battlefield: [Heritage]);
            return (seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat())).Facade;
        }

        static Permanent Bears(GameFacade game) => game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Single(c => c.Name == "Grizzly Bears");

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Build();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var question = await Next(prompts);
        while (live.LiveStack.IsEmpty) question = await Answer(live, prompts, question, Command(live, question));
        while (resolved && Resolving(live, question)) question = await Answer(live, prompts, question, Command(live, question));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Build,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(resolved ? 0 : 1, replay.LiveStack.Count);
        Assert.Equal(resolved, CombatAbilities.HasDoubleStrike(Bears(replay)));

        foreach (var (game, channel, asked) in new[] { (live, prompts, question), (replay, repeated, restored) })
        {
            var prompt = asked;
            while (Resolving(game, prompt)) prompt = await Answer(game, channel, prompt, Command(game, prompt));
            Assert.True(CombatAbilities.HasDoubleStrike(Bears(game)));
        }
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        // An ability asks its "you may" after it has left the stack.
        static bool Resolving(GameFacade game, PromptDto prompt) =>
            !game.LiveStack.IsEmpty || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));

        GameCommand Command(GameFacade game, PromptDto prompt)
        {
            if (prompt.AttackOptions is not null)
                return new DeclareAttackersCommand([.. game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
                    .Select((c, i) => new AttackerDeclarationDto(c.InstanceId, game.Seats[^(1 + (i % (seats - 1)))].Id))]);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand))) return new ChooseYesNoCommand(true);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return new ChooseTargetsCommand([Bears(game).InstanceId]);
            return SnapshotReplayTests.NextCommand(game, prompt);
        }

        static Task<PromptDto> Next(Channel<PromptDto> from) => from.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> from, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(from);
        }
    }
}
