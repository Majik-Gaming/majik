using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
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
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Several targets in one slot, played: an attack trigger with up to seven, targets that stop being legal before it
/// resolves (CR 608.2b, 400.7), a trigger with no legal target (CR 603.3d), "and/or" nouns, and several cards moved at once
/// (CR 115.1, 601.2c, 611.2c).</summary>
public sealed class SeveralTargetsInAGameTests
{
    private const string Cruiser = "K't'inga-Class Battle Cruiser";
    private const string Angel = "Angel of the Ruins";
    private const string Scorn = "Sea God's Scorn";
    private const string KlingonWarrior = "Defense Force Aggressor";
    private const string Warrior = "Elvish Warrior";
    private const string Klingon = "Warship Flight Crew";
    private const string Bear = "Grizzly Bears";

    private static TestGame Seats(int seats) => new(
        bob: new(), carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);

    private static Permanent Put(TestGame game, Player owner, string name) => (Permanent)game.Place(owner, name);

    private static bool Flies(Permanent creature) => CombatAbilities.HasKeyword(creature, "Flying");

    private static void Library(TestGame game)
    {
        foreach (var seat in game.Players)
            for (var i = 0; i < 4; i++) game.Place(seat, Bear, ZoneType.Library);
    }

    private static Permanent Flagship(TestGame game, Player owner)
    {
        var card = CardDefinition.Creature("Fixture Flagship", "", 2, 8).WithAbility(TriggerProductGame.Frame(
            "Whenever this creature attacks", "up to seven target attacking creatures gain flying until end of turn"));
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(card.Build(), owner));
    }

    /// <summary>Alice attacks with the flagship and <paramref name="others"/> bears; <paramref name="chosen"/> bears are targeted;
    /// <paramref name="meanwhile"/> acts while the trigger is on the stack. Returns what flew as blockers were declared.</summary>
    private static async Task<(TargetRequest Request, bool[] Flying)> Attack(
        int seats, int chosen, Action<TestGame, List<Permanent>>? meanwhile = null, int others = 9)
    {
        using var game = Seats(seats);
        Library(game);
        game.SetTurn(game.Alice);
        var ship = Flagship(game, game.Alice);
        var bears = Enumerable.Range(0, others).Select(_ => Put(game, game.Alice, Bear)).ToList();
        foreach (var creature in bears.Prepend(ship)) creature.HasSummoningSickness = false;
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([.. bears.Prepend(ship).Select(a => new AttackerDeclaration(a, game.Bob))]));
        TargetRequest? asked = null;
        script.OtherTargets = request =>
        {
            asked = request;
            return [.. bears.Take(chosen)];
        };
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            meanwhile?.Invoke(game, bears);
            return PriorityAction.Pass;
        });
        bool[]? flying = null;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            flying = [.. bears.Select(Flies)];
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        asked.Should().NotBeNull();
        flying.Should().NotBeNull();
        return (asked!, flying!);
    }

    [Theory]
    [InlineData(2, 7)]
    [InlineData(4, 7)]
    [InlineData(2, 0)]
    [InlineData(4, 3)]
    public async Task UpToSevenOfTheAttackersGainFlying(int seats, int chosen)
    {
        var (request, flying) = await Attack(seats, chosen);

        (request.MinTargets, request.MaxTargets).Should().Be((0, 7));
        request.LegalCandidates.Should().HaveCount(10);
        flying.Should().Equal(Enumerable.Range(0, 9).Select(i => i < chosen));
    }

    [Fact]
    public async Task SixtyAttackersOfferSixtyTargets()
    {
        var (request, flying) = await Attack(2, 7, others: 59);

        request.LegalCandidates.Should().HaveCount(60);
        flying.Should().Equal(Enumerable.Range(0, 59).Select(i => i < 7));
    }

    // CR 608.2b: an illegal target gets nothing and the others are still affected; CR 400.7: one that left and came back is a
    // new object, and no target of this ability.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATargetThatLeftIsPassedOver(bool returns)
    {
        var (_, flying) = await Attack(2, 3, (game, bears) =>
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(bears[1], ZoneType.Battlefield, ZoneType.Exile);
            if (returns) game.Services.Zones.MoveCard(bears[1], ZoneType.Exile, ZoneType.Battlefield);
        });

        flying.Take(3).Should().Equal(true, false, true);
        flying.Skip(3).Should().AllBeEquivalentTo(false);
    }

    [Fact]
    public async Task EveryTargetIllegalDoesNothing()
    {
        var (_, flying) = await Attack(2, 3, (game, bears) =>
        {
            using var scope = game.Game.EnterScope();
            foreach (var bear in bears.Take(3)) game.Services.Zones.MoveCard(bear, ZoneType.Battlefield, ZoneType.Graveyard);
        });

        flying.Should().AllBeEquivalentTo(false);
    }

    // CR 603.3d: "one or two target" with no legal target puts nothing on the stack. The Cruiser is itself neither noun.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCruiserWithNoKlingonOrWarriorAsksNothing(int seats)
    {
        using var game = Seats(seats);
        var theirs = Put(game, game.Bob, KlingonWarrior);
        var bear = Put(game, game.Alice, Bear);
        game.Enter(game.Alice, Cruiser);
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        game.Services.Stack.Count.Should().Be(0);
        (Flies(theirs), Flies(bear)).Should().Be((false, false));
    }

    // "Klingons and/or Warriors": one of each, both, or one noun alone, and one object is never chosen twice (CR 115.3).
    [Theory]
    [InlineData(2, KlingonWarrior, Warrior)]
    [InlineData(4, Klingon, Warrior)]
    [InlineData(2, Klingon, null)]
    [InlineData(4, KlingonWarrior, null)]
    public async Task TheCruiserGivesFlyingToOneOrTwoOfEitherNoun(int seats, string first, string? second)
    {
        using var game = Seats(seats);
        var targets = new[] { first, second }.OfType<string>().Select(name => Put(game, game.Alice, name)).ToList();
        var bear = Put(game, game.Alice, Bear);
        var theirs = Put(game, game.Players[^1], Warrior);
        TargetRequest? asked = null;
        game.Script(game.Alice).OtherTargets = request =>
        {
            asked = request;
            return [.. targets];
        };

        game.Enter(game.Alice, Cruiser);
        await game.ResolveAsync();

        (asked!.MinTargets, asked.MaxTargets).Should().Be((1, 2));
        asked.LegalCandidates.Should().BeEquivalentTo(targets);
        targets.Should().OnlyContain(target => Flies(target));
        (Flies(bear), Flies(theirs)).Should().Be((false, false));
    }

    // CR 205.2, 205.3: any two of artifacts, enchantments and what is both.
    [Theory]
    [InlineData(2, "Bident of Thassa", "Sol Ring")]
    [InlineData(4, "Bident of Thassa", "Glorious Anthem")]
    [InlineData(4, "Sol Ring", "Glorious Anthem")]
    public async Task TheAngelExilesAnyTwoArtifactsAndOrEnchantments(int seats, string first, string second)
    {
        using var game = Seats(seats);
        var one = Put(game, game.Bob, first);
        var two = Put(game, game.Players[^1], second);
        var kept = Put(game, game.Bob, Bear);
        TargetRequest? asked = null;
        game.Script(game.Alice).OtherTargets = request =>
        {
            asked = request;
            return [one, two];
        };

        var angel = (Permanent)game.Enter(game.Alice, Angel);
        await game.ResolveAsync();

        (asked!.MinTargets, asked.MaxTargets).Should().Be((0, 2));
        asked.LegalCandidates.Should().BeEquivalentTo([angel, one, two]);
        (one.Zone, two.Zone, kept.Zone, angel.Zone).Should()
            .Be((ZoneType.Exile, ZoneType.Exile, ZoneType.Battlefield, ZoneType.Battlefield));
    }

    // CR 400.3, 603.2c: permanents of two owners go to their two hands in one event.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScornReturnsPermanentsOfTwoOwnersAtOnce(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var mine = Put(game, game.Alice, Bear);
        var theirs = Put(game, game.Players[^1], "Glorious Anthem");
        var kept = Put(game, game.Bob, Warrior);
        game.AddMana(game.Alice, "{4}{U}{U}");
        var card = game.Place(game.Alice, Scorn, ZoneType.Hand);
        var together = new List<bool>();
        game.Services.EventBus.Subscribe<Majik.Core.Events.CardMovedEvent>(
            moved =>
            {
                if (moved.Card == mine || moved.Card == theirs) together.Add(mine.Zone == ZoneType.Hand && theirs.Zone == ZoneType.Hand);
            });
        game.Script(game.Alice).OtherTargets = _ => [mine, theirs];

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        (mine.Zone, theirs.Zone, kept.Zone).Should().Be((ZoneType.Hand, ZoneType.Hand, ZoneType.Battlefield));
        game.Alice.Zones.Hand.GetCards().Should().Contain(mine);
        game.Players[^1].Zones.Hand.GetCards().Should().Contain(theirs);
        together.Should().Equal(true, true);
    }

    // A fork taken with the spell and its three targets on the stack resolves on its own cards, and the live game is as it was.
    [Fact]
    public async Task AForkWithThreeTargetsOnTheStackReturnsItsOwnCards()
    {
        using var game = Seats(3);
        game.SetTurn(game.Alice);
        var chosen = new[] { Put(game, game.Alice, Bear), Put(game, game.Bob, Bear), Put(game, game.Players[^1], Bear) };
        game.AddMana(game.Alice, "{4}{U}{U}");
        var card = game.Place(game.Alice, Scorn, ZoneType.Hand);
        game.Script(game.Alice).OtherTargets = _ => [.. chosen];
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();

        var fork = SandboxGame.From(game.Players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        chosen.Select(c => fork.State.CardMap[c.InstanceId].Zone).Should().AllBeEquivalentTo(ZoneType.Hand);
        chosen.Should().OnlyContain(c => c.Zone == ZoneType.Battlefield);
        await game.ResolveAsync();
        chosen.Should().OnlyContain(c => c.Zone == ZoneType.Hand);
    }

    // A game saved while three seats wait for the targets replays to the same board once they are named.
    [Fact]
    public async Task SavedAtTheTargetPromptThenReplayedAtThreeSeats()
    {
        const int seed = 352460973;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Scorn], Battlefield: ["Island", "Island", "Island", "Island", "Island", "Island", Bear]),
            new Seat(Battlefield: [Bear]), new Seat(Battlefield: [Bear])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var spell = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Scorn);
        var targets = live.Seats.SelectMany(p => p.Zones.Battlefield.CardsView).Where(c => c.Name == Bear)
            .Select(c => c.InstanceId).ToArray();
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var pending = await Next(prompts);
        while (!pending.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
        {
            var command = pending.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : SnapshotReplayTests.NextCommand(live, pending);
            pending = await Answer(live, prompts, pending, command);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            game => game.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        restored.ExpectedKinds.Should().Equal(pending.ExpectedKinds);

        (await Finish(replay, repeated, restored)).Should().Be(await Finish(live, prompts, pending));

        async Task<string> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            prompt = await Answer(facade, queue, prompt, new ChooseTargetsCommand(targets));
            while (facade.Seats.Sum(p => p.Zones.Battlefield.CardsView.Count(c => c.Name == Bear)) > 0)
            {
                var command = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([])
                    : SnapshotReplayTests.NextCommand(facade, prompt);
                prompt = await Answer(facade, queue, prompt, command);
            }

            facade.Seats.Should().OnlyContain(p => p.Zones.Hand.CardsView.Any(c => c.Name == Bear));
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
