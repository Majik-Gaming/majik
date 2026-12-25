using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>A permanent that is a copy of a Class has a level of its own: it starts at 1, gains levels like the Class and
/// has each level's abilities (CR 707.2, 717.2a, 717.2b), at two and four seats.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class CopyOfAClassInAGameTests
{
    private const string Innkeeper = "Innkeeper's Talent";

    private static readonly string[] Library = ["Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes"];

    /// <summary>Every Class the engine builds, so a new one is checked with no change here.</summary>
    private static readonly string[] Classes = [.. AbilityCatalog.Pool()
        .Where(row => row.OracleText?.Contains(": Level 2", StringComparison.Ordinal) == true)
        .Select(row => row.Name)
        .Where(name => CardImplementation.IsPlayable(name, out _) || ImplementedCardNames.FactoryBackedNames.Contains(name))
        .Order(StringComparer.Ordinal)];

    public static TheoryData<string, int> EveryClass()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in Classes)
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }
        return data;
    }

    [Fact]
    public void ThePlayableClassesAreAmongThem() => Classes.Should().Contain([Innkeeper, "Alchemist's Talent", "Artist's Talent"]);

    /// <summary>CR 717.2a: only the next level, each once; the original keeps its own.</summary>
    [Theory]
    [MemberData(nameof(EveryClass))]
    public async Task CopyEnchantmentGainsEachLevelInOrderAndLeavesTheOriginalAlone(string name, int seats)
    {
        using var game = Table(seats);
        var original = Put(game, game.Game.PlayersAsSetUp[seats - 1], name);
        using (game.Game.EnterScope()) original.ClassState!.LevelUpTo(2).Should().BeTrue();
        var copy = await EnterAsACopy(game, original);

        await GainsEachLevelInOrder(game, copy);

        original.ClassState!.CurrentLevel.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(EveryClass))]
    public async Task ATokenCopyGainsEachLevelInOrderAndLeavesTheOriginalAlone(string name, int seats)
    {
        using var game = Table(seats);
        var original = Put(game, game.Game.PlayersAsSetUp[seats - 1], name);
        using (game.Game.EnterScope())
        {
            original.ClassState!.LevelUpTo(2).Should().BeTrue();
            TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones);
        }
        await game.ResolveAsync();
        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().First(p => p.IsToken && p.ClassState is not null);

        await GainsEachLevelInOrder(game, token);

        original.ClassState!.CurrentLevel.Should().Be(2);
    }

    /// <summary>CR 707.2, 717.2b: at the end of the copy its abilities are gone and the level stays; as a copy of another Class
    /// it has the abilities of that level at once.</summary>
    [Theory]
    [MemberData(nameof(EveryClass))]
    public async Task ACopyThatEndsHasNoLevelAbilitiesAndALaterCopyKeepsTheLevel(string name, int seats)
    {
        using var game = Table(seats);
        var last = game.Game.PlayersAsSetUp[seats - 1];
        var mirror = Put(game, game.Alice, "Honor of the Pure");
        CopyEffects.RegisterCopy(game.Services.Effects, mirror, Put(game, last, name), expiresAtEndOfTurn: true);
        await GainsEachLevelInOrder(game, mirror);
        var token = game.Place(game.Alice, new Creature("Token", "", 1, 1) { IsToken = true });

        game.Services.Effects.ExpireEndOfTurn();

        NameOf(game, mirror).Should().Be("Honor of the Pure");
        mirror.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
        token.GetEffectivePower().Should().Be(1, "no level ability outlives the copy");

        CopyEffects.RegisterCopy(game.Services.Effects, mirror, Put(game, last, Innkeeper), expiresAtEndOfTurn: true);
        mirror.ClassState!.CurrentLevel.Should().Be(3, "a level is a designation of the permanent, not of the Class");
        using (game.Game.EnterScope()) token.Counters.Add(CounterType.PlusOnePlusOne, 1);
        token.HasEffectiveKeyword("Ward").Should().BeTrue();
        await CannotLevel(game, mirror);
    }

    /// <summary>CR 707.2, 717.2b: a Class that was a copy of another until end of turn has its own abilities again, at the
    /// level it reached meanwhile, and gains the next one. The same after two copies, one over the other, and in a fork.</summary>
    [Theory]
    [MemberData(nameof(EveryClass))]
    public async Task AClassThatWasACopyOfAnotherGoesOnFromItsLevel(string name, int seats)
    {
        using var game = Table(seats);
        var last = game.Game.PlayersAsSetUp[seats - 1];
        var real = Put(game, game.Alice, name);
        var own = real.ClassState;
        CopyEffects.RegisterCopy(game.Services.Effects, real, Put(game, last, Innkeeper), expiresAtEndOfTurn: true);
        CopyEffects.RegisterCopy(game.Services.Effects, real, Put(game, last, "Alchemist's Talent"), expiresAtEndOfTurn: true);
        await Level(game, real, 2);
        Levels(real).Select(a => a.CanActivateNow(game.Alice, game.Context(game.Alice))).Should().Equal(false, true);

        var fork = Fork(game.Game);
        var there = (Permanent)fork.State.CardMap[real.InstanceId];
        using (fork.Game.EnterScope()) fork.Game.Services.Effects.ExpireEndOfTurn();
        there.ClassState!.CurrentLevel.Should().Be(2);
        using (fork.Game.EnterScope()) there.ClassState.LevelUpTo(3).Should().BeTrue();

        game.Services.Effects.ExpireEndOfTurn();

        NameOf(game, real).Should().Be(name);
        real.ClassState.Should().BeSameAs(own, "its own abilities read it");
        real.ClassState!.CurrentLevel.Should().Be(2);
        Levels(real).Select(a => a.CanActivateNow(game.Alice, game.Context(game.Alice))).Should().Equal(false, true);
        await Level(game, real, 3);
        await CannotLevel(game, real);
    }

    /// <summary>The card of the report: ward at level 2, doubled counters at level 3, for the copy's controller alone.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfInnkeepersTalentHasItsLevelAbilities(int seats)
    {
        using var game = Table(seats);
        var last = game.Game.PlayersAsSetUp[seats - 1];
        var copy = await EnterAsACopy(game, Put(game, last, Innkeeper));
        var (bear, theirs) = (Put(game, game.Alice, "Grizzly Bears"), Put(game, last, "Grizzly Bears"));
        using (game.Game.EnterScope())
        {
            bear.Counters.Add(CounterType.PlusOnePlusOne, 1);
            theirs.Counters.Add(CounterType.PlusOnePlusOne, 1);
        }

        bear.HasEffectiveKeyword("Ward").Should().BeFalse();
        await Level(game, copy, 2);
        bear.HasEffectiveKeyword("Ward").Should().BeTrue();
        theirs.HasEffectiveKeyword("Ward").Should().BeFalse("its controller's Class is level 1");

        await Level(game, copy, 3);
        game.Script(game.Alice).QueueTargets([bear]);
        await game.RunTurnAsync(game.Alice);
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3, "one, and the level 1 ability's one twice over");
    }

    /// <summary>CR 717.2a: Artist's Talent, noncreature spells cost {1} less.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfArtistsTalentHasItsLevelAbilities(int seats)
    {
        using var game = Table(seats);
        var last = game.Game.PlayersAsSetUp[seats - 1];
        var copy = await EnterAsACopy(game, Put(game, last, "Artist's Talent"));
        await Level(game, copy, 2);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Volcanic Hammer", ZoneType.Hand), last)).Should().BeTrue("{1}{R} costs {R}");
        game.Script(game.Alice).QueueYesNo(false); // its level 1 ability
        await game.ResolveAsync();
        last.LifeTotal.Should().Be(17);
    }

    /// <summary>CR 717.2a: Bandit's Talent, each opponent with one or fewer cards in hand loses 2 life in their upkeep.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfBanditsTalentHasItsLevelAbilities(int seats)
    {
        using var game = Table(seats);
        var copy = await EnterAsACopy(game, Put(game, game.Alice, "Bandit's Talent"));
        await Level(game, copy, 2);
        await game.RunTurnAsync(game.Bob);
        game.Bob.LifeTotal.Should().Be(18);

        game.SetTurn(game.Alice);
        await Level(game, copy, 3);
        var hand = game.Alice.Zones.Hand.GetCards().Count();
        await game.RunTurnAsync(game.Alice, 4);
        game.Alice.Zones.Hand.GetCards().Count().Should().Be(hand + 1 + (seats - 1), "the draw step's card and one for each empty hand");
    }

    // ── Forks and saved games ──────────────────────────────────────────────────────────

    [Fact]
    public async Task AForkAndAForkOfItHaveTheCopysLevelAndRaiseTheirOwn()
    {
        using var game = Table(2);
        var copy = await EnterAsACopy(game, Put(game, game.Bob, Innkeeper));
        var bear = Put(game, game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope()) bear.Counters.Add(CounterType.PlusOnePlusOne, 1);
        await Level(game, copy, 2);

        var first = Fork(game.Game);
        var second = Fork(first.Game);
        var there = (Permanent)first.State.CardMap[copy.InstanceId];
        var again = (Permanent)second.State.CardMap[there.InstanceId];
        ((Permanent)first.State.CardMap[bear.InstanceId]).HasEffectiveKeyword("Ward").Should().BeTrue();
        (there.ClassState!.CurrentLevel, again.ClassState!.CurrentLevel).Should().Be((2, 2));
        using (second.Game.EnterScope()) again.ClassState.LevelUpTo(3).Should().BeTrue();

        (copy.ClassState!.CurrentLevel, there.ClassState.CurrentLevel).Should().Be((2, 2), "each game has its own");
    }

    private const int Seed = 356614836;

    [Fact]
    public async Task SavedGamesReplayFromTheLevelAbilityAndFromTheLevelledCopy()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var card = live.Alice.Zones.Hand.CardsView.Single();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);

        await Until(() => Copy(live) is not null, p => p.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
            ? new CastSpellCommand(card.InstanceId, [], null, null) : null);
        var copy = Copy(live)!;
        copy.ClassState!.CurrentLevel.Should().Be(1);
        await Until(() => live.LiveStack.Count == 1, p =>
            p.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == copy.InstanceId) is { } level
                ? new ActivateAbilityCommand(copy.InstanceId, level.AbilityId) : null);
        await Replays(level: 1);
        await Until(() => live.LiveStack.Count == 0, _ => null);
        copy.ClassState.CurrentLevel.Should().Be(2);
        await Replays(level: 2);

        async Task Until(Func<bool> done, Func<PromptDto, GameCommand?> act)
        {
            for (var answered = 0; !done(); answered++)
            {
                answered.Should().BeLessThan(100);
                var command = prompt.ChoiceView is not null && prompt.Candidates is { Count: > 0 } offered
                    ? new ChoiceCommand(prompt.ChoiceView.Kind, [offered[0].InstanceId])
                    : (prompt.PlayerId == live.Alice.Id ? act(prompt) : null)
                        ?? (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                            : SnapshotReplayTests.NextCommand(live, prompt));
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Next(prompts);
            }
        }

        async Task Replays(int level)
        {
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);
            Copy(replay)!.ClassState!.CurrentLevel.Should().Be(level);
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
                .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
        }

        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Copy Enchantment"], Battlefield: ["Island", "Island", "Island", "Forest"]),
            new Seat(Battlefield: [Innkeeper])).Facade;

        static Permanent? Copy(GameFacade facade) =>
            facade.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().SingleOrDefault(p => !p.HasType(CardType.Land));

        static Task<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    // ── Helpers ────────────────────────────────────────────────────────────────────────

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: Library);
        var game = seats == 4 ? new TestGame(seat, seat, seat, dave: seat) : new TestGame(seat, seat);
        game.SetTurn(game.Alice);
        return game;
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static async Task<Permanent> EnterAsACopy(TestGame game, Permanent original)
    {
        var card = (Permanent)game.Place(game.Alice, "Copy Enchantment", ZoneType.Hand);
        game.Script(game.Alice).QueueFromPile(_ => original);
        game.AddMana(game.Alice, "2U");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
        NameOf(game, card).Should().Be(original.Name);
        return card;
    }

    private static async Task GainsEachLevelInOrder(TestGame game, Permanent copy)
    {
        copy.ClassState!.CurrentLevel.Should().Be(1);
        Levels(copy).Should().HaveCount(2);
        foreach (var next in new[] { 2, 3 })
        {
            Levels(copy).Select(a => a.CanActivateNow(game.Alice, game.Context(game.Alice))).Should().Equal(next == 2, next == 3);
            await Level(game, copy, next);
        }
        await CannotLevel(game, copy);
    }

    private static async Task CannotLevel(TestGame game, Permanent copy)
    {
        foreach (var level in Levels(copy))
        {
            game.AddMana(game.Alice, "9WUBRG");
            (await game.ActivateAsync(game.Alice, level)).Should().BeFalse();
        }
        game.Alice.EmptyManaPool();
    }

    private static async Task Level(TestGame game, Permanent copy, int level)
    {
        game.AddMana(game.Alice, "9WUBRG");
        (await game.ActivateAsync(game.Alice, Levels(copy)[level - 2])).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.EmptyManaPool();
        copy.ClassState!.CurrentLevel.Should().Be(level);
    }

    private static ActivatedAbility[] Levels(Permanent copy) =>
        [.. copy.Abilities.OfType<ActivatedAbility>().Where(a => a.IsSorcerySpeed)];

    private static string NameOf(TestGame game, Permanent permanent) => game.Services.Effects.Compute(permanent).Name;

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
