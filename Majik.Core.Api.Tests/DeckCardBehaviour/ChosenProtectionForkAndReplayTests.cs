using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// The protection chosen as a spell or an activated ability resolves (CR 608.2d, 702.16) in a game that is forked, saved
/// at the question and replayed, or left by the player who is asked (CR 800.4a).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ChosenProtectionForkAndReplayTests
{
    private const int Seed = 6908;
    private const string Mother = "Mother of Runes";
    private const string Lions = "Savannah Lions";

    public static TheoryData<string> Sources => new() { Mother, "Apostle's Blessing", "Brave the Elements" };

    private static async Task<Permanent> PutOnTheStack(TestGame game, string source)
    {
        var lions = (Permanent)game.Place(game.Alice, Lions);
        if (source == Mother)
        {
            var mother = (Permanent)game.Place(game.Alice, Mother);
            (await game.ActivateAsync(game.Alice, mother.Abilities.OfType<ActivatedAbility>().Single(), lions)).Should().BeTrue();
            return lions;
        }

        var spell = game.Place(game.Alice, source, ZoneType.Hand);
        game.AddMana(game.Alice, source == "Brave the Elements" ? "W" : "1W");
        (await (source == "Brave the Elements"
            ? game.CastAsync(game.Alice, spell) : game.CastAsync(game.Alice, spell, lions))).Should().BeTrue();
        return lions;
    }

    private static IEnumerable<string> Qualities(ICard card) => card.Abilities.OfType<ProtectionAbility>().Select(a => a.Quality);

    // A copy of a stack refuses any activated ability on it (StackCopyReason.UnsupportedActivation), so the ability is
    // activated in the copy; the spells are copied from the stack.
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task AForkAsksItsOwnQuestion(string source)
    {
        using var live = new TestGame();
        var lions = source == Mother ? (Permanent)live.Place(live.Alice, Lions) : await PutOnTheStack(live, source);
        var mother = source == Mother ? (Permanent)live.Place(live.Alice, Mother) : null;
        mother?.ClearSummoningSickness();

        var scripts = new Dictionary<string, ScriptedAgent>();
        var fork = SandboxGame.From(live.Players, new GameRandom(Seed), p =>
        {
            var script = scripts[p.Name] = new ScriptedAgent { PlainAnswers = true };
            script.QueueChoiceIndex(3); // Red
            return script;
        }, live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var forkLions = fork.State.CardMap[lions.InstanceId];
        if (mother is not null)
        {
            var copy = fork.State.CardMap[mother.InstanceId];
            scripts[live.Alice.Name].QueueTargets([forkLions]);
            scripts[live.Alice.Name].QueuePriority(new PriorityAction.ActivateAbility(
                copy.Abilities.OfType<ActivatedAbility>().Single(), []));
        }

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Qualities(forkLions).Should().Equal("red");
        Qualities(lions).Should().BeEmpty("the fork's answer is its own");

        if (mother is not null)
        {
            mother.IsTapped.Should().BeFalse();
            (await live.ActivateAsync(live.Alice, mother.Abilities.OfType<ActivatedAbility>().Single(), lions)).Should().BeTrue();
        }

        live.Services.Stack.GetAll().Should().ContainSingle();
        live.Script(live.Alice).QueueChoiceIndex(1); // Blue
        await live.ResolveAsync();
        Qualities(lions).Should().Equal("blue");
        Qualities(forkLions).Should().Equal("red");
    }

    private static bool IsQuality(PromptDto p) => p.ChoiceView?.Kind == "PickOne"
        && p.Label?.Contains("protection", StringComparison.OrdinalIgnoreCase) == true;

    private static Permanent LionsOf(GameFacade game) =>
        (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == Lions);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static GameCommand Choose(PromptDto p, string label) =>
        new ChoiceCommand(p.ChoiceView!.Kind, [p.ChoiceOptions!.Single(o => o.Label == label).Id]) { PlayerId = p.PlayerId };

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task SavingAtTheQuestionAsksItAgainAndGrantsOnce(string source)
    {
        GameFacade Position()
        {
            var table = LiveTable.Create(
                source == Mother
                    ? new Seat(Battlefield: [Mother, Lions])
                    : new Seat(Hand: [source], Battlefield: [Lions, "Plains", "Plains"]),
                new Seat(Battlefield: ["Grizzly Bears"]));
            foreach (var creature in table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()) creature.ClearSummoningSickness();
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));

        var used = false;
        var prompt = await Next(prompts);
        while (!IsQuality(prompt))
        {
            GameCommand command;
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            {
                prompt.Candidates!.Select(c => c.InstanceId).Should().NotContain(
                    live.Bob.Zones.Battlefield.CardsView.Select(c => c.InstanceId), "only a creature you control is offered");
                command = new ChooseTargetsCommand([LionsOf(live).InstanceId]);
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) command = new ChooseManaCommand([]);
            else if (!used && prompt.PlayerId == live.Alice.Id && Use(prompt) is { } use) (used, command) = (true, use);
            else command = SnapshotReplayTests.NextCommand(live, prompt);
            await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }

        GameCommand? Use(PromptDto p)
        {
            if (source == Mother)
            {
                var mother = live.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == Mother);
                return p.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == mother.InstanceId) is { } offer
                    ? new ActivateAbilityCommand(mother.InstanceId, offer.AbilityId) : null;
            }

            var spell = live.Alice.Zones.Hand.CardsView.FirstOrDefault(c => c.Name == source);
            return spell is not null && p.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true ? LiveTable.Cast(spell) : null;
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayed = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => replayed.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayed);
        while (!IsQuality(restored)) restored = await Next(replayed);

        restored.PlayerId.Should().Be(live.Alice.Id).And.Be(prompt.PlayerId);
        restored.ChoiceOptions!.Select(o => o.Label).Should().Equal(prompt.ChoiceOptions!.Select(o => o.Label));
        Fingerprint(replay).Should().Be(Fingerprint(live));
        Qualities(LionsOf(replay)).Should().BeEmpty();

        await live.SubmitAsync(Choose(prompt, "Red")).WaitAsync(HangGuard.Bound);
        await replay.SubmitAsync(Choose(restored, "Red")).WaitAsync(HangGuard.Bound);
        IsQuality(await Next(prompts)).Should().BeFalse();
        IsQuality(await Next(replayed)).Should().BeFalse();
        Qualities(LionsOf(live)).Should().Equal("red");
        Qualities(LionsOf(replay)).Should().Equal("red");
        Fingerprint(replay).Should().Be(Fingerprint(live));

        // Saved after the answer: the choice is in the log and is not asked again.
        var later = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var laterIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var answered = await GameFacade.FromSnapshot(later, Position).WaitAsync(HangGuard.Bound);
        Qualities(LionsOf(answered)).Should().Equal("red");
        Fingerprint(answered).Should().Be(Fingerprint(live));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task AControllerWhoLeavesAtTheQuestionEndsIt(string source)
    {
        var table = LiveTable.Create(
            source == Mother
                ? new Seat(Battlefield: [Mother, Lions])
                : new Seat(Hand: [source], Battlefield: [Lions, "Plains", "Plains"]),
            new Seat(Battlefield: [Lions]), new Seat());
        using var facade = table.Facade;
        var lions = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Lions);
        var theirs = (Permanent)table.In(table.Bob, ZoneType.Battlefield, Lions);
        var use = source == Mother ? null : table.In(table.Alice, ZoneType.Hand, source);
        var mother = source == Mother ? table.In(table.Alice, ZoneType.Battlefield, Mother) : null;
        table.PreferTargets.Add(lions.InstanceId);
        var losses = new List<PlayerLostEvent>();
        facade.EventBus.Subscribe<PlayerLostEvent>(losses.Add);
        var departures = new List<Task>();
        table.CancelPrompt = p =>
        {
            if (departures.Count > 0 || !IsQuality(p)) return false;
            departures.Add(facade.ConcedeAsync(table.Alice.Id));
            return true;
        };
        var playedOn = false;

        await table.RunAsync(p =>
        {
            if (!table.AliceTurn || !table.IsMain || table.StackCount != 0) return null;
            if (use is not null) return use.Zone == ZoneType.Hand ? LiveTable.Cast(use) : null;
            return p.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == mother!.InstanceId) is { } offer
                ? new ActivateAbilityCommand(mother!.InstanceId, offer.AbilityId) : null;
        }, _ =>
        {
            playedOn |= departures.Count > 0 && table.StackCount == 0;
            return null;
        }, maxTurns: 2).WaitAsync(HangGuard.Bound);
        await Task.WhenAll(departures).WaitAsync(HangGuard.Bound);

        table.Problems.Should().BeEmpty();
        departures.Should().ContainSingle();
        losses.Should().ContainSingle(l => l.Player == table.Alice);
        table.Prompts.Count(IsQuality).Should().Be(1, "nobody else is asked");
        Qualities(theirs).Should().BeEmpty();
        lions.Zone.Should().NotBe(ZoneType.Battlefield);
        playedOn.Should().BeTrue("the other two players go on");
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
    }

    // Bob's creature goes back to Bob when Alice leaves, so there is still something to choose for (CR 800.4a, 800.4g-h).
    [Fact]
    public async Task ASurvivorChoosesForABorrowedCreatureWhoseControllerLeaves()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Mother]), new Seat(Battlefield: [Lions]), new Seat());
        using var facade = table.Facade;
        var mother = table.In(table.Alice, ZoneType.Battlefield, Mother);
        var lions = (Permanent)table.In(table.Bob, ZoneType.Battlefield, Lions);
        using (facade.Game.EnterScope()) facade.Game.Services.Effects.Register(ControlEffects.Gain(lions, table.Alice));
        table.PreferTargets.Add(lions.InstanceId);
        var asked = new List<Guid>();
        Task? departure = null;
        table.CancelPrompt = p =>
        {
            if (!IsQuality(p)) return false;
            asked.Add(p.PlayerId);
            if (departure is not null) return false;
            departure = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };
        table.ChoiceAnswer = p => IsQuality(p) ? (ChoiceCommand)Choose(p, "Blue") : null;
        var granted = new List<string>();

        await table.RunAsync(p => table.IsMain && table.StackCount == 0
            && p.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == mother.InstanceId) is { } offer
                ? new ActivateAbilityCommand(mother.InstanceId, offer.AbilityId) : null,
            _ =>
            {
                if (departure is not null) granted.AddRange(Qualities(lions));
                return null;
            }, maxTurns: 2).WaitAsync(HangGuard.Bound);
        await departure!.WaitAsync(HangGuard.Bound);

        table.Problems.Should().BeEmpty();
        lions.Controller.Should().BeSameAs(table.Bob);
        asked.Should().HaveCount(2);
        asked[0].Should().Be(table.Alice.Id);
        asked[1].Should().NotBe(table.Alice.Id);
        granted.Should().NotBeEmpty().And.OnlyContain(q => q == "blue");
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
    }

    [Theory]
    [InlineData(Mother)]
    [InlineData("Apostle's Blessing")]
    public async Task ATargetTakenByAnotherPlayerAsksNothing(string source)
    {
        using var game = new TestGame();
        var lions = await PutOnTheStack(game, source);
        game.Services.Effects.Register(ControlEffects.Gain(lions, game.Bob));
        lions.Controller.Should().BeSameAs(game.Bob);

        await game.ResolveAsync();

        Qualities(lions).Should().BeEmpty("CR 608.2b: the target is no longer a creature you control");
        game.Services.Decisions.FallbacksTaken.Should().Be(0, "no question was left unanswered");
    }

    [Fact]
    public async Task BraveTheElementsReadsTheGroupAsItResolves()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Brave the Elements", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue("no colour and no creature is needed to cast it");
        var before = game.Place(game.Alice, Lions);
        var theirs = game.Place(game.Bob, Lions);
        game.Script(game.Alice).QueueChoiceIndex(3); // Red
        await game.ResolveAsync();
        var after = game.Place(game.Alice, Lions);

        Qualities(before).Should().Equal("red");
        Qualities(theirs).Should().BeEmpty();
        Qualities(after).Should().BeEmpty("CR 611.2c: the set is fixed as the effect begins");
    }
}
