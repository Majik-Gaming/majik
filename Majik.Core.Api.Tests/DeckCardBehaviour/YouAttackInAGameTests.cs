using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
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
using System.Text.Json;
using System.Threading.Channels;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>"Whenever you attack" and its kin (CR 508.1, 508.3, 508.4, 603.2, 603.3a): once for a declaration, read as it is
/// made, for the player who controls the ability.</summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("each card cast by a player and attacked past: split between players and a planeswalker, at two and four seats")]
public sealed class YouAttackInAGameTests
{
    private static readonly string[] Library = [.. Enumerable.Repeat("Island", 12)];

    private static TestGame Seats(int seats) =>
        seats == 2 ? new TestGame(new(Deck: Library), new(Deck: Library))
            : seats == 3 ? new TestGame(new(Deck: Library), new(Deck: Library), new(Deck: Library))
            : new TestGame(new(Deck: Library), new(Deck: Library), new(Deck: Library), dave: new(Deck: Library));

    private static Permanent Creature(TestGame game, Player owner, string name = "Grizzly Bears")
    {
        var creature = (Permanent)game.Place(owner, name);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static CombatPlan Split(TestGame game, Player you, params Permanent[] attackers)
    {
        var foes = game.Players.Where(seat => seat != you).ToArray();
        return new CombatPlan([.. attackers.Select((a, i) => new AttackerDeclaration(a, foes[i % foes.Length]))]);
    }

    private static int Hand(Player player) => player.Zones.Hand.GetCards().Count();

    // Cards a turn draws, without the draw for the turn: what the abilities of the declaration drew.
    private static async Task<int> DrawnAfterAttacking(TestGame game, Player you, CombatPlan plan,
        Action? atDamage = null)
    {
        var before = 0;
        var after = -1;
        game.SetTurn(you);
        game.Script(you).QueueAttackers(plan);
        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ => before = Hand(you));
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            after = Hand(you);
            atDamage?.Invoke();
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        after.Should().BeGreaterThan(-1, "priority comes in the combat damage step");
        return after - before;
    }

    private static Permanent Listener(TestGame game, Player owner, string line)
    {
        var frame = Majik.Core.Api.Tests.Families.TriggerProductGame.Frame(line, "draw a card");
        var card = CardDefinition.Artifact("Listener", "").WithAbility(frame).Build();
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(card, owner));
    }

    // CR 508.3 — once, whatever the number of creatures and of players attacked.
    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 1)]
    [InlineData(3, 5)]
    [InlineData(4, 5)]
    public async Task YouAttackTriggersOnceForTheDeclaration(int seats, int attackers)
    {
        using var game = Seats(seats);
        Listener(game, game.Alice, "Whenever you attack");
        var creatures = Enumerable.Range(0, attackers).Select(_ => Creature(game, game.Alice)).ToArray();

        (await DrawnAfterAttacking(game, game.Alice, Split(game, game.Alice, creatures))).Should().Be(1);
    }

    // CR 508.3 — "two or more" counts the declaration.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(5, 1)]
    public async Task TwoOrMoreCountsTheDeclaredCreatures(int attackers, int draws)
    {
        using var game = Seats(3);
        Listener(game, game.Alice, "Whenever you attack with two or more creatures");
        var creatures = Enumerable.Range(0, attackers).Select(_ => Creature(game, game.Alice)).ToArray();

        (await DrawnAfterAttacking(game, game.Alice, Split(game, game.Alice, creatures))).Should().Be(draws);
    }

    // CR 603.2 — only those the noun names are counted.
    [Theory]
    [InlineData("Goblin Piker", "Grizzly Bears", 0)]
    [InlineData("Goblin Piker", "Goblin Piker", 1)]
    public async Task ANounCountsOnlyItsCreatures(string first, string second, int draws)
    {
        using var game = Seats(2);
        Listener(game, game.Alice, "Whenever you attack with two or more Goblins");
        var plan = Split(game, game.Alice, Creature(game, game.Alice, first), Creature(game, game.Alice, second));

        (await DrawnAfterAttacking(game, game.Alice, plan)).Should().Be(draws);
    }

    // CR 508.4 — the tokens Hanweir Garrison puts onto the battlefield attacking were never declared.
    [Theory]
    [InlineData("Whenever you attack with two or more creatures", 0)]
    [InlineData("Whenever you attack", 1)]
    public async Task ACreaturePutOntoTheBattlefieldAttackingIsNotCounted(string line, int draws)
    {
        using var game = Seats(2);
        Listener(game, game.Alice, line);
        var garrison = Creature(game, game.Alice, "Hanweir Garrison");

        (await DrawnAfterAttacking(game, game.Alice, Split(game, game.Alice, garrison))).Should().Be(draws);
        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Human Token").Should().Be(2);
    }

    // CR 508.3 — "you attack" asks who attacks, not what is attacked: a planeswalker alone is attacked.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AttackingOnlyAPlaneswalkerIsAttacking(int seats)
    {
        using var game = Seats(seats);
        Listener(game, game.Alice, "Whenever you attack");
        Listener(game, game.Alice, "Whenever one or more creatures you control attack");
        var walker = (Permanent)game.Place(game.Players[^1], "Jace Beleren");
        using (game.Game.EnterScope()) walker.Counters.Add(CounterType.Loyalty, 5);
        var plan = new CombatPlan([new AttackerDeclaration(Creature(game, game.Alice), walker)]);

        (await DrawnAfterAttacking(game, game.Alice, plan)).Should().Be(2, "two abilities, each once");
    }

    // CR 508.3, 603.2 — the source is one of "your creatures": it counts when it attacks, alone or among the others.
    [Fact]
    public async Task ASourceThatAttacksIsCounted()
    {
        using var game = Seats(3);
        var bard = Creature(game, game.Alice, "Bard, Heir of Girion");
        (await DrawnAfterAttacking(game, game.Alice, Split(game, game.Alice, bard))).Should().Be(1);

        using var other = Seats(3);
        var consultant = Creature(other, other.Alice, "Seasoned Consultant");
        var power = 0;
        await DrawnAfterAttacking(other, other.Alice,
            Split(other, other.Alice, consultant, Creature(other, other.Alice), Creature(other, other.Alice)),
            () => power = consultant.GetEffectivePower());
        power.Should().Be(3, "it is the third attacker, and gets +2/+0");
    }

    // CR 603.2 — two abilities of one player watch one declaration, each with its own count.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    public async Task TwoWatchersEachCountForThemselves(int attackers, int draws)
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Military Intelligence");
        game.Place(game.Alice, "Overwhelming Instinct");
        var creatures = Enumerable.Range(0, attackers).Select(_ => Creature(game, game.Alice)).ToArray();

        (await DrawnAfterAttacking(game, game.Alice, Split(game, game.Alice, creatures))).Should().Be(draws);
    }

    // CR 613.1d — what the attackers are is read through the layers: a creature made a Lizard is one, one that lost the type is
    // not.
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task HiredClawCountsTheTypesTheAttackersHaveNow(bool madeALizard, int damage)
    {
        using var game = Seats(2);
        var claw = Creature(game, game.Alice, "Hired Claw");
        var attacker = madeALizard ? Creature(game, game.Alice) : claw;
        game.Services.Effects.Register(madeALizard ? TypeEffects.AddSubtype(attacker, CardSubtype.Lizard)
            : TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(attacker));
        var life = 0;
        if (madeALizard) game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ => life = game.Bob.LifeTotal);
        await DrawnAfterAttacking(game, game.Alice, Split(game, game.Alice, attacker));

        life.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(20 - attacker.GetEffectivePower() - damage);
    }

    // CR 508.8 — no attackers, no declaration to watch; CR 109.5 — another player's attack is not yours.
    [Fact]
    public async Task NoDeclarationAndAnotherPlayersDeclarationTriggerNothing()
    {
        using var game = Seats(3);
        Listener(game, game.Alice, "Whenever you attack");
        var theirs = Creature(game, game.Bob);
        var drew = 0;
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => drew += e.Player == game.Alice ? 1 : 0);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueAttackers(Split(game, game.Bob, theirs));

        await game.RunTurnAsync(game.Bob);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([]));
        await game.RunTurnAsync(game.Alice, 3);

        drew.Should().Be(1, "the draw for Alice's turn alone");
    }

    // CR 500.8, 508.1 — each combat phase has its declaration.
    [Fact]
    public async Task AnAdditionalCombatPhaseTriggersAgain()
    {
        using var game = Seats(2);
        Listener(game, game.Alice, "Whenever you attack");
        var celebrant = Creature(game, game.Alice, "Combat Celebrant");
        var bears = Creature(game, game.Alice);
        var drew = 0;
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => drew += e.Player == game.Alice ? 1 : 0);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(Split(game, game.Alice, celebrant, bears));
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueAttackers(Split(game, game.Alice, bears));

        await game.RunTurnAsync(game.Alice);

        drew.Should().Be(3, "the draw for the turn and one for each declaration");
    }

    // CR 603.2, 113.7a, 603.3a — the declaration is what triggered: a creature or the source gone before the ability
    // resolves changes nothing, and a control change after it triggered does not move it.
    [Theory]
    [InlineData("an attacker leaves")]
    [InlineData("the source leaves")]
    [InlineData("the source is stolen")]
    public async Task WhatHappensAfterItTriggeredChangesNothing(string what)
    {
        using var game = Seats(3);
        var listener = Listener(game, game.Alice, "Whenever you attack with two or more creatures");
        var creatures = new[] { Creature(game, game.Alice), Creature(game, game.Alice) };
        var drew = new List<Player>();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(Split(game, game.Alice, creatures));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, ctx =>
        {
            ctx.Stack.Count.Should().Be(1);
            game.Services.EventBus.Subscribe<CardDrawnEvent>(e => drew.Add(e.Player));
            if (what == "an attacker leaves") game.Leave(creatures[0], ZoneType.Exile);
            else if (what == "the source leaves") game.Leave(listener, ZoneType.Exile);
            else listener.ChangeController(game.Bob);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        drew.Should().Equal(game.Alice);
    }

    // CR 109.5, 603.3a — a stolen source watches its new controller's attacks; CR 707.2 — a copy has the ability too.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenSourceAndACopyWatchForTheirController(int seats)
    {
        using var game = Seats(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var fortress = (Permanent)game.Place(alice, "Escarpment Fortress");
        using (game.Game.EnterScope()) fortress.ChangeController(bob);
        var theirs = new[] { Creature(game, bob), Creature(game, bob) };
        // Bob clones the stolen creature: two objects with the ability, one controller.
        var clone = game.Place(bob, "Clone", ZoneType.Hand);
        game.SetTurn(bob);
        game.AddMana(bob, "3U");
        game.Script(bob).QueueFromBattlefield(fortress);
        (await game.CastAsync(bob, clone)).Should().BeTrue();
        await game.ResolveAsync();
        ((Permanent)clone).GetEffectiveName().Should().Be("Escarpment Fortress");

        (await DrawnAfterAttacking(game, bob, Split(game, bob, theirs))).Should().Be(2);
    }

    // CR 603.3b — two players' abilities for one declaration: only the attacker's controller watches "you".
    [Fact]
    public async Task OnlyTheAttackingPlayersAbilityTriggers()
    {
        using var game = Seats(2);
        Listener(game, game.Alice, "Whenever you attack");
        Listener(game, game.Bob, "Whenever you attack");
        var drew = new List<Player>();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(Split(game, game.Alice, Creature(game, game.Alice)));
        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ =>
            game.Services.EventBus.Subscribe<CardDrawnEvent>(e => drew.Add(e.Player)));

        await game.RunTurnAsync(game.Alice);

        drew.Should().Equal(game.Alice);
    }

    // The firing on the stack is in a fork and in a fork of the fork, with its controller, and resolves there as in the game.
    [Fact]
    public async Task AFiringOnTheStackResolvesInAForkOfAFork()
    {
        using var game = Seats(3);
        Listener(game, game.Alice, "Whenever you attack with two or more creatures");
        var creatures = new[] { Creature(game, game.Alice), Creature(game, game.Alice) };
        SandboxGame? first = null;
        SandboxGame? second = null;
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(Split(game, game.Alice, creatures));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            first = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            second = SandboxGame.From(first.Game.Players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
                first.Game.Services.Stack, first.Game.Services.TurnState, first.Game.Services.Cards);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        var inFirst = first!.State.PlayerFor(game.Alice);
        foreach (var (fork, alice) in new[] { (second!, second!.State.PlayerFor(inFirst)), (first, inFirst) })
        {
            using var scope = fork.Driver.Open();
            fork.Driver.SetPosition(alice, 2, StepStateType.DeclareAttackers);
            var hand = Hand(alice);
            fork.Game.Services.Stack.Count.Should().Be(1);
            ((TriggeredAbility)fork.Game.Services.Stack.Top!).Controller.Should().BeSameAs(alice);
            await fork.Driver.PriorityRoundAsync();
            Hand(alice).Should().Be(hand + 1);
        }
    }

    // A save taken with the firing on the stack replays to the same stack and the same result.
    [Fact]
    public async Task ASaveWithTheFiringOnTheStackReplaysTheSame()
    {
        const int seed = 6296;
        static GameFacade Table() =>
            LiveTable.Create(new Seat(Battlefield: ["Military Intelligence", "Grizzly Bears", "Grizzly Bears"]), new Seat())
                .Facade;
        static int Cards(GameFacade game) => game.Alice.Zones.Hand.CardsView.Count;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var question = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
            question = await Answer(live, prompts, question, question.AttackOptions is null
                ? SnapshotReplayTests.NextCommand(live, question)
                : new DeclareAttackersCommand([.. live.Alice.Zones.Battlefield.CardsView
                    .Where(c => c.Name == "Grizzly Bears").Select(c => new AttackerDeclarationDto(c.InstanceId, live.Bob.Id))]));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var before = Cards(live);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        replay.LiveStack.Count.Should().Be(1);

        foreach (var (game, channel, asked) in new[] { (live, prompts, question), (replay, repeated, restored) })
        {
            var prompt = asked;
            while (!game.LiveStack.IsEmpty) prompt = await Answer(game, channel, prompt, new PassPriorityCommand());
            Cards(game).Should().Be(before + 1);
        }

        static Task<PromptDto> Next(Channel<PromptDto> from) => from.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> from, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(from);
        }
    }

    public static TheoryData<string, int> Cards()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in new[]
        {
            "Bard, Heir of Girion", "Escarpment Fortress", "Meddling Youths", "Metropolis Angel", "Military Intelligence",
            "Overwhelming Instinct", "Seasoned Consultant", "Tide Skimmer", "Boosted Sloop", "Jolene, Plundering Pugilist",
        })
        {
            data.Add(card, 2);
            data.Add(card, 4);
        }
        return data;
    }

    // Each card as a player gets it, cast and played whole: the attackers split between the players and a planeswalker.
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task EveryLineOfTheCardWorks(string name, int seats)
    {
        using var game = seats == 2
            ? new TestGame(new(Deck: Library), new(Deck: Library), playersGame: true)
            : new TestGame(new(Deck: Library), new(Deck: Library), new(Deck: Library), dave: new(Deck: Library),
                playersGame: true);
        var (alice, bob) = (game.Alice, game.Bob);
        var last = game.Players[^1];
        var walker = (Permanent)game.Place(bob, "Jace Beleren");
        using (game.Game.EnterScope()) walker.Counters.Add(CounterType.Loyalty, 5);
        var card = game.Place(alice, name, ZoneType.Hand);
        game.SetTurn(alice);
        game.AddMana(alice, "WWWWUUUURRRRBBBBGGGG");
        (await game.CastAsync(alice, card)).Should().BeTrue($"{name} is playable");
        await game.ResolveAsync();
        var source = (Permanent)card;
        source.Zone.Should().Be(ZoneType.Battlefield);

        var keywords = name switch
        {
            "Bard, Heir of Girion" => new[] { "Reach", "Vigilance" },
            "Escarpment Fortress" => ["Defender", "Reach"],
            "Meddling Youths" => ["Haste"],
            "Metropolis Angel" or "Tide Skimmer" => ["Flying"],
            _ => [],
        };
        keywords.Should().OnlyContain(keyword => source.HasEffectiveKeyword(keyword));

        var crewer = name == "Boosted Sloop" ? Creature(game, alice) : null;

        // Three attackers that every noun counts: flying, and a +1/+1 counter. The source stays home.
        var attackers = Enumerable.Range(0, 3).Select(_ =>
        {
            var creature = Creature(game, alice, "Wind Drake");
            using (game.Game.EnterScope()) creature.Counters.Add(CounterType.PlusOnePlusOne);
            return creature;
        }).ToArray();
        if (name == "Bard, Heir of Girion")
            attackers.Should().OnlyContain(c => c.GetEffectivePower() == 4, "other creatures get +1/+1");
        if (name == "Escarpment Fortress")
            attackers.Should().OnlyContain(c => c.GetEffectivePower() == 4, "other creatures get +1/+0");

        var declared = new List<AttackerDeclaration> { new(attackers[0], bob), new(attackers[1], last), new(attackers[2], walker) };
        if (name == "Jolene, Plundering Pugilist")
            using (game.Game.EnterScope()) attackers[0].Counters.Add(CounterType.PlusOnePlusOne); // power 4
        if (name == "Boosted Sloop")
        {
            // Crewed at the beginning of combat (CR 702.122a), the Vehicle attacks with the others.
            var crew = source.Abilities.OfType<IActivatedAbility>().Single();
            game.Script(alice).QueuePriorityAt(StepStateType.BeginningOfCombat,
                _ => new PriorityAction.ActivateAbility(crew, []));
            game.Script(alice).QueueChoice(_ => [crewer!]);
            declared.Add(new AttackerDeclaration(source, bob));
            source.HasEffectiveKeyword("Menace").Should().BeTrue();
        }
        var plan = new CombatPlan([.. declared]);
        var graveyard = () => alice.Zones.Graveyard.GetCards().Count();
        var buried = graveyard();
        var power = name == "Seasoned Consultant" ? source.GetEffectivePower() : 0;
        var during = 0;
        var clues = () => alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Clue Token");
        var drawn = await DrawnAfterAttacking(game, alice, plan,
            () => during = source.IsEffectivelyCreature() ? source.GetEffectivePower() : 0);

        var (draws, investigated, pump) = name switch
        {
            "Meddling Youths" => (0, 1, 0),
            "Boosted Sloop" or "Jolene, Plundering Pugilist" => (0, 0, 0), // Sloop draws one and discards one
            "Seasoned Consultant" => (0, 0, 2),
            _ => (1, 0, 0),
        };
        drawn.Should().Be(draws);
        clues().Should().Be(investigated);
        if (name == "Seasoned Consultant") during.Should().Be(power + pump, "+2/+0 until end of turn");
        if (name == "Boosted Sloop")
        {
            during.Should().Be(3, "the crewed Vehicle is a creature in combat");
            (graveyard() - buried).Should().Be(1, "it draws a card, then discards a card");
        }
        if (name == "Jolene, Plundering Pugilist")
        {
            Permanent Treasure() => alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == "Treasure Token");
            Treasure().Should().NotBeNull();
            var life = bob.LifeTotal;
            game.AddMana(alice, "RR");
            (await game.ActivateAsync(alice, source.Abilities.OfType<IActivatedAbility>().Single(), bob)).Should().BeTrue();
            await game.ResolveAsync();
            bob.LifeTotal.Should().Be(life - 1);
            alice.Zones.Battlefield.GetCards().Should().NotContain(c => c.Name == "Treasure Token", "it is the cost");
        }
    }
}
