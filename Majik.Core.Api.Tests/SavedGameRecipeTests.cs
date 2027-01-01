using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #6381 — a full game is saved with what makes it again: the source the driver really ran on for a
/// seeded game (given or not), the secret root for a private one. CR 103.1, 103.3, 401.2.
/// </summary>
[Trait("NotAGuard", "plays, saves and restores games")]
public sealed class SavedGameRecipeTests
{
    private static readonly string[] Names = ["Alice", "Bob", "Carol", "Dave"];

    /// <summary>A null seed is a game started without an RNG; 0 is a seed like any other.</summary>
    [Theory]
    [InlineData(2, null)]
    [InlineData(4, null)]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(2, 12345)]
    [InlineData(4, 12345)]
    public async Task ASeededGameIsRestoredFromTheSourceItRanOn(int seats, int? seed)
    {
        static GameFacade Build(int seats) => GameFacade.Create(Table(seats));
        using var original = new Seated();
        GameSnapshot saved;
        using (DeterministicIdScope.Push(new DeterministicIdSource(94)))
        {
            original.Take(Build(seats));
            original.Facade.DefaultSeed = 99;
            await original.Facade.StartFullGameAsync(seats - 1, maxTurns: 6,
                rng: seed is { } given ? new GameRandom(given) : null);
            saved = await original.SaveAtThePrompt();
        }
        saved.Seed.Should().Be(seed ?? 99);
        saved.StartingSeat.Should().Be(seats - 1);

        using var restored = new Seated();
        await GameFacade.FromSnapshot(saved, () => Build(seats), restored.Watch).WaitAsync(HangGuard.Bound);

        await SameFromHereOn(original, restored, commands: 3 * seats);
    }

    /// <summary>CR 511.1 — the end of combat step's priority is a prompt a save can be made at.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGameSavedInTheEndOfCombatStepGoesOnFromThere(int seats)
    {
        using var original = new Seated();
        GameSnapshot saved;
        using (DeterministicIdScope.Push(new DeterministicIdSource(94)))
        {
            original.Take(GameFacade.Create(Table(seats)));
            await original.Facade.StartFullGameAsync(0, maxTurns: 4, rng: new GameRandom(7));
            while ((await original.Pending()).LegalActions is null
                   || original.Facade.CurrentPhase != Majik.Core.StateMachine.StepStateType.EndOfCombat)
                await original.Play(1);
            saved = await original.SaveAtThePrompt();
        }

        using var restored = new Seated();
        await GameFacade.FromSnapshot(saved, () => GameFacade.Create(Table(seats)), restored.Watch).WaitAsync(HangGuard.Bound);

        restored.Facade.CurrentPhase.Should().Be(Majik.Core.StateMachine.StepStateType.EndOfCombat);
        await SameFromHereOn(original, restored, commands: 3 * seats);
    }

    /// <summary>CR 725.1 — a game saved at the first prompt after "End the turn" resolved is made again from its answers.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGameSavedRightAfterTheTurnWasEndedGoesOnFromThere(int seats)
    {
        static GameSetup Decks(int seats)
        {
            var repo = new EmbeddedCardRepository();
            var names = Enumerable.Range(0, 40).Select(i => i % 4 == 0 ? "Time Stop" : "Island").ToArray();
            List<ICard> Deck() => names.Select(name => (ICard)DeckCardShellBuilder.Build(repo.GetByName(name)!)).ToList();
            return new GameSetup(Names.Take(seats).Select(name => new SeatSetup(name, Deck())).ToArray(), repo, new GameOptions());
        }
        bool Ended(GameFacade facade) =>
            facade.Seats.Any(seat => seat.Zones.Exile.GetCards().Any(card => card.Name == "Time Stop"));
        using var original = new Seated();
        GameSnapshot saved;
        using (DeterministicIdScope.Push(new DeterministicIdSource(94)))
        {
            original.Take(GameFacade.Create(Decks(seats)));
            await original.Facade.StartFullGameAsync(0, maxTurns: 40, rng: new GameRandom(5));
            for (var i = 0; i < 1000 && !Ended(original.Facade); i++) await original.Play(1);
            saved = await original.SaveAtThePrompt();
        }
        Ended(original.Facade).Should().BeTrue("a Time Stop was cast and resolved");

        using var restored = new Seated();
        await GameFacade.FromSnapshot(saved, () => GameFacade.Create(Decks(seats)), restored.Watch).WaitAsync(HangGuard.Bound);

        Zones(restored.Facade).Should().Equal(Zones(original.Facade));
        await SameFromHereOn(original, restored, commands: 3 * seats);
    }

    /// <summary>CR 707.2 — a game saved with a copy of a copy on the battlefield is made again with it,
    /// the ability each copy added included.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGameSavedWithACopyOfACopyGoesOnFromThere(int seats)
    {
        static GameSetup Decks(int seats)
        {
            var repo = EmbeddedCardRepository.Shared;
            var names = Enumerable.Range(0, 40)
                .Select(i => (i % 4) switch { 0 => "Phantasmal Image", 1 => "Ornithopter", _ => "Island" }).ToArray();
            List<ICard> Deck() => names.Select(name => (ICard)DeckCardShellBuilder.Build(repo.GetByName(name)!)).ToList();
            return new GameSetup(Names.Take(seats).Select(name => new SeatSetup(name, Deck())).ToArray(), repo, new GameOptions());
        }
        static List<int> Added(GameFacade game) => game.Seats
            .SelectMany(seat => seat.Zones.Battlefield.GetCards())
            .Where(card => card.Name == "Phantasmal Image")
            .Select(card => CopyEffects.RebindablePrintedAbilities((Permanent)card).OfType<ITriggeredAbility>().Count())
            .ToList();
        using var original = new Seated();
        GameSnapshot saved;
        using (DeterministicIdScope.Push(new DeterministicIdSource(94)))
        {
            original.Take(GameFacade.Create(Decks(seats)));
            await original.Facade.StartFullGameAsync(0, maxTurns: 40, rng: new GameRandom(5));
            for (var i = 0; i < 2000 && !Added(original.Facade).Contains(2); i++) await original.Play(1);
            saved = await original.SaveAtThePrompt();
        }
        Added(original.Facade).Should().Contain(2, "an Image that copies an Image adds the ability again");

        using var restored = new Seated();
        await GameFacade.FromSnapshot(saved, () => GameFacade.Create(Decks(seats)), restored.Watch).WaitAsync(HangGuard.Bound);

        Added(restored.Facade).Should().Equal(Added(original.Facade));
        await SameFromHereOn(original, restored, commands: 3 * seats);
    }

    [Fact]
    public async Task ASeededBuildResumesAfterIdsAlreadyIssuedByItsScope()
    {
        static GameFacade Build()
        {
            var repository = EmbeddedCardRepository.Shared;
            var setup = Table(2);
            var seats = setup.Seats.Select(seat => seat with
            {
                Deck = [.. seat.Deck, DeckCardShellBuilder.Build(repository.GetByName("Liliana of the Veil")!)],
            }).ToArray();
            return GameFacade.Create(setup with { Cards = repository, Seats = seats });
        }
        using var original = new Seated();
        GameSnapshot save;
        using (DeterministicIdScope.Push(new DeterministicIdSource(83)))
        {
            _ = DeterministicIdScope.NewId();
            original.Take(Build());
            await original.Facade.StartFullGameAsync(1, maxTurns: 3, rng: new GameRandom(0));
            save = await original.SaveAtThePrompt();
        }

        using var restored = new Seated();
        await GameFacade.FromSnapshot(save, Build, restored.Watch).WaitAsync(HangGuard.Bound);
        restored.Facade.Seats.Select(seat => seat.Id).Should().Equal(save.SeatIds!);
        static Guid[] LoyaltyIds(GameFacade facade) => facade.Seats.SelectMany(seat =>
                seat.Zones.Hand.GetCards().Concat(seat.Zones.Library.GetCards()))
            .SelectMany(card => card.Abilities.OfType<LoyaltyAbility>().Select(ability => ability.Id)).ToArray();
        LoyaltyIds(original.Facade).Should().NotBeEmpty();
        LoyaltyIds(restored.Facade).Should().Equal(LoyaltyIds(original.Facade));
        await SameFromHereOn(original, restored, commands: 6);
    }

    private sealed class OpaqueIds : IDeterministicIdSource
    {
        private readonly DeterministicIdSource _source = new(97);
        public Guid NextId() => _source.NextId();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOpaqueIdSourceCannotBeSaved(bool usedToBuild)
    {
        using var game = new Seated();
        using (usedToBuild ? DeterministicIdScope.Push(new OpaqueIds()) : null)
            game.Take(GameFacade.Create(Table(2)));
        await game.Facade.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(13),
            idSource: usedToBuild ? null : new OpaqueIds());
        await game.Pending();

        Action save = () => game.Facade.SaveSnapshot();
        save.Should().Throw<InvalidOperationException>().WithMessage("*cannot be saved for replay*");
    }

    [Fact]
    public void AGameWithoutARunDoesNotUseTheSavingFlowsIdSource()
    {
        using var game = GameFacade.Create(Table(2));
        var recipe = game.SaveSnapshot().Replay;
        using var unrelated = DeterministicIdScope.Push(new DeterministicIdSource(83));
        _ = DeterministicIdScope.NewId();

        Assert.Equal(recipe, game.SaveSnapshot().Replay);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APrivateGameIsRestoredFromItsRoot(int seats)
    {
        using var original = new Seated();
        original.Take(GameFacade.CreatePrivate(() => Table(seats)));
        await original.Facade.StartFullGameAsync(maxTurns: 6);
        var saved = await original.SaveAtThePrompt();
        saved.Seed.Should().Be(0);
        saved.StartingSeat.Should().NotBeNull();

        using var restored = new Seated();
        await GameFacade.FromSnapshot(saved, () => Table(seats), restored.Watch).WaitAsync(HangGuard.Bound);
        await SameFromHereOn(original, restored, commands: 3 * seats);

        // A save of the restored game restores too, also from the recipe and the log kept apart.
        var again = await restored.SaveAtThePrompt();
        using var second = new Seated();
        await GameFacade.Rehydrate(() => Table(seats), again.Replay!, again.Log, again.EngineBuildId,
            again.StartingSeat!.Value, second.Watch).WaitAsync(HangGuard.Bound);
        await SameFromHereOn(restored, second, commands: seats);
    }

    [Theory]
    [InlineData(true, 220)]
    [InlineData(false, 150)]
    public async Task AGameRestoresItsSpellsTokensAndCombat(bool hidden, int commands)
    {
        static GameSetup Decks()
        {
            var repo = new EmbeddedCardRepository();
            var names = Enumerable.Repeat("Mountain", 8).Concat(Enumerable.Repeat("Lightning Bolt", 4))
                .Concat(Enumerable.Repeat("Young Pyromancer", 6)).Concat(Enumerable.Repeat("Raise the Alarm", 4))
                .Concat(Enumerable.Repeat("Plains", 8)).ToArray();
            List<ICard> Deck() => names.Select(name => (ICard)DeckCardShellBuilder.Build(repo.GetByName(name)!)).ToList();
            return new GameSetup([new SeatSetup("Alice", Deck()), new SeatSetup("Bob", Deck())], repo, new GameOptions());
        }

        using var original = new Seated();
        GameSnapshot saved;
        using (hidden ? null : DeterministicIdScope.Push(new DeterministicIdSource(94)))
        {
            // The all-zero root and a fixed seed, so the game this test plays is the same every run.
            original.Take(hidden
                ? GameFacade.CreatePrivate(Decks, PrivateGameRandomness.FromRoot(new byte[32]))
                : GameFacade.Create(Decks()));
            // The host makes something of its own between building and starting: the run's ids start after it.
            if (!hidden) _ = DeterministicIdScope.NewId();
            await original.Facade.StartFullGameAsync(maxTurns: 20, rng: hidden ? null : new GameRandom(3));
            await original.Play(commands);
            saved = await original.SaveAtThePrompt();
        }
        saved.Log.Select(l => l.Command).Should().Contain(c => c is PlayLandCommand)
            .And.Contain(c => c is CastSpellCommand).And.Contain(c => c is DeclareAttackersCommand);

        using var restored = new Seated();
        await (hidden
            ? GameFacade.FromSnapshot(saved, Decks, restored.Watch)
            : GameFacade.FromSnapshot(saved, () => GameFacade.Create(Decks()), restored.Watch)).WaitAsync(HangGuard.Bound);
        Zones(restored.Facade).Should().Contain(zone => zone.Contains("Soldier") || zone.Contains("Elemental"), "a token is made");
        await SameFromHereOn(original, restored, commands: 30);
    }

    [Fact]
    public async Task APrivateGameRestoresADeparture()
    {
        using var original = new Seated();
        original.Take(GameFacade.CreatePrivate(() => Table(4)));
        await original.Facade.StartFullGameAsync(maxTurns: 6);
        await original.Play(6);
        var pending = await original.Pending();
        var leaving = original.Facade.Seats.First(seat => seat.Id != pending.PlayerId);
        var conceded = original.Facade.ConcedeAsync(leaving.Id);
        // The departure is taken up, and recorded, as the game goes on.
        await original.Play(4);
        await conceded.WaitAsync(HangGuard.Bound);
        var saved = await original.SaveAtThePrompt();
        saved.Log.Select(l => l.Command).OfType<LoggedDeparture>().Should().ContainSingle();

        using var restored = new Seated();
        await GameFacade.FromSnapshot(saved, () => Table(4), restored.Watch).WaitAsync(HangGuard.Bound);
        restored.Facade.Seats.Single(seat => seat.Name == leaving.Name).HasLost.Should().BeTrue();
        Zones(restored.Facade).Should().Equal(Zones(original.Facade));
    }

    [Fact]
    public async Task APrivateGameStartedWithoutASeatDrawsAndRecordsTheStarter()
    {
        // CR 103.1 — a root whose draw is not the first seat.
        var root = new byte[32];
        while (PrivateGameRandomness.FromRoot(root).GetStream(RandomPurpose.Start).Next(2) != 1) root[0]++;

        using var drawn = new Seated();
        drawn.Take(GameFacade.CreatePrivate(() => Table(2), PrivateGameRandomness.FromRoot(root)));
        await drawn.Facade.StartFullGameAsync(maxTurns: 1);
        (await drawn.SaveAtThePrompt()).StartingSeat.Should().Be(1);
        (await drawn.Pending()).PlayerId.Should().Be(drawn.Facade.Seats[1].Id, "the starting player decides first (CR 103.5)");

        using var chosen = new Seated();
        chosen.Take(GameFacade.CreatePrivate(() => Table(2), PrivateGameRandomness.FromRoot(root)));
        await chosen.Facade.StartFullGameAsync(0, maxTurns: 1);
        (await chosen.SaveAtThePrompt()).StartingSeat.Should().Be(0);
    }

    [Fact]
    public async Task ASaveWithoutASoundRecipeIsRefusedBeforeAnyGameIsBuilt()
    {
        using var hidden = new Seated();
        hidden.Take(GameFacade.CreatePrivate(() => Table(2)));
        await hidden.Facade.StartFullGameAsync(maxTurns: 1);
        var privateSave = await hidden.SaveAtThePrompt();
        using var open = new Seated();
        open.Take(GameFacade.Create(Table(2)));
        await open.Facade.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(0));
        var seededSave = await open.SaveAtThePrompt();

        static GameFacade NoFacade() => throw new InvalidOperationException("a game was built");
        static GameSetup NoSetup() => throw new InvalidOperationException("the setup was asked for");

        var recipe = privateSave.Replay!;
        var broken = new ReplayRecipe?[]
        {
            null,
            new(),
            recipe with { Version = ReplayRecipe.CurrentVersion + 1 },
            recipe with { Mode = "something else" },
            recipe with { Root = null },
            recipe with { Root = recipe.Root![..20] },
            recipe with { Root = "not base64" },
            recipe with { Setup = null },
            recipe with { MaxTurns = -1 },
            seededSave.Replay! with { Root = recipe.Root },
        };
        foreach (var replay in broken)
        {
            var save = privateSave with { Replay = replay };
            await Refused(() => GameFacade.FromSnapshot(save, NoSetup), "*different version of Majik*");
            await Refused(() => GameFacade.FromSnapshot(save, NoFacade), "*different version of Majik*");
            await Refused(() => GameFacade.Rehydrate(NoSetup, replay!, [], save.EngineBuildId, 0), "*different version of Majik*");
        }

        await Refused(() => GameFacade.FromSnapshot(privateSave with { StartingSeat = null }, NoSetup), "*different version of Majik*");
        await Refused(() => GameFacade.FromSnapshot(privateSave with { EngineBuildId = "another" }, NoSetup), "*different version of Majik*");
        await Refused(() => GameFacade.Rehydrate(NoSetup, recipe, [], "another", 0), "*different version of Majik*");
        await Refused(() => GameFacade.FromSnapshot(seededSave with { Replay = null }, NoFacade), "*different version of Majik*");

        // A single priority round is not a full game, and a private game records its starter only when it starts.
        using var round = GameFacade.Create(Table(2));
        await round.StartAsync();
        round.SaveSnapshot().Replay.Should().BeNull();
        using var waiting = GameFacade.CreatePrivate(() => Table(2));
        waiting.SaveSnapshot().Replay.Should().BeNull();

        // Each kind of save has its own entry.
        await FluentActions.Awaiting(() => GameFacade.FromSnapshot(privateSave, NoFacade)).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => GameFacade.FromSnapshot(seededSave, NoSetup)).Should().ThrowAsync<ArgumentException>();

        // Another setup: found before anything is built from it.
        var built = 0;
        foreach (var other in new[] { Table(2, deck: 19), Table(3), Table(2, first: 1) })
        {
            await RefusesOtherSetup(() => GameFacade.FromSnapshot(privateSave, () => other, _ => built++), recipe);
        }
        built.Should().Be(0);

        static async Task Refused(Func<Task> restore, string message) =>
            await restore.Should().ThrowAsync<InvalidOperationException>().WithMessage(message);
    }

    public static TheoryData<bool, string, string?> MalformedRecipeFields()
    {
        var cases = new TheoryData<bool, string, string?>();
        foreach (var mode in new[] { false, true })
        {
            (string Path, string WrongType, string? Invalid)[] fields =
            [
                ("Replay.Version", "\"1\"", "-1"),
                ("Replay.Mode", "[]", "\"other\""),
                ("Replay.MaxTurns", "\"3\"", "-1"),
                ("Replay.SeatCount", "\"2\"", "1"),
                ("Replay.ScopedBuild", "1", mode ? "true" : "false"),
                ("StartingSeat", "true", "2"),
                ("Seed", "\"12\"", mode ? "12" : "2147483648"),
                .. (mode
                    ? new (string, string, string?)[]
                    {
                        ("Replay.Root", "[]", "\"truncated\""),
                        ("Replay.Setup", "[]", "\"incomplete\""),
                        ("Replay.SetupEnd", "true", "0"),
                    }
                    : new (string, string, string?)[]
                    {
                        ("Replay.BuildIds", "[]", null),
                        ("Replay.BuildIds.Seed", "[]", "2147483648"),
                        ("Replay.BuildIds.Counter", "false", "-1"),
                        ("Replay.RunIds", "[]", null),
                        ("Replay.RunIds.Seed", "[]", "2147483648"),
                        ("Replay.RunIds.Counter", "false", "-1"),
                    }),
            ];
            foreach (var (path, wrongType, invalid) in fields)
            {
                cases.Add(mode, path, null); // missing
                cases.Add(mode, path, "null");
                cases.Add(mode, path, wrongType);
                if (invalid is not null) cases.Add(mode, path, invalid);
            }
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(MalformedRecipeFields))]
    public async Task ADamagedRecipeNeverCallsTheFactory(bool privateGame, string path, string? replacement)
    {
        using var original = new Seated();
        using (DeterministicIdScope.Push(new DeterministicIdSource(83)))
        {
            original.Take(privateGame ? GameFacade.CreatePrivate(() => Table(2)) : GameFacade.Create(Table(2)));
            await original.Facade.StartFullGameAsync(1, maxTurns: 3, rng: privateGame ? null : new GameRandom(12));
        }
        var json = JsonSerializer.SerializeToNode(await original.SaveAtThePrompt())!;
        var parts = path.Split('.');
        var parent = json;
        foreach (var part in parts[..^1]) parent = parent[part]!;
        if (replacement is null) parent.AsObject().Remove(parts[^1]);
        else parent[parts[^1]] = JsonNode.Parse(replacement);

        var called = false;
        GameSetup Fresh() { called = true; return Table(2); }
        var error = await Record.ExceptionAsync(async () =>
        {
            var save = json.Deserialize<GameSnapshot>()!;
            using var restored = await (privateGame ? GameFacade.FromSnapshot(save, Fresh)
                : GameFacade.FromSnapshot(save, () => GameFacade.Create(Fresh()))).WaitAsync(HangGuard.Bound);
        });
        called.Should().BeFalse();
        error.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be(GameSnapshot.DifferentVersionMessage);
    }

    /// <summary>An empty log entry once ended the replay there, so an earlier position loaded as the saved one.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ALogWithAnEmptyEntryNeverCallsTheFactory(bool privateGame, bool onlyTheCommand)
    {
        using var original = new Seated();
        original.Take(privateGame ? GameFacade.CreatePrivate(() => Table(2)) : GameFacade.Create(Table(2)));
        await original.Facade.StartFullGameAsync(1, maxTurns: 3, rng: privateGame ? null : new GameRandom(12));
        await original.Play(4);
        var json = JsonSerializer.SerializeToNode(await original.SaveAtThePrompt())!;
        if (onlyTheCommand) json["Log"]![1]!["Command"] = null;
        else json["Log"]![1] = null;
        var save = json.Deserialize<GameSnapshot>()!;

        var called = false;
        GameSetup Fresh() { called = true; return Table(2); }
        GameFacade FreshFacade() => GameFacade.Create(Fresh());
        Func<Task>[] entries = privateGame
            ? [() => GameFacade.FromSnapshot(save, Fresh),
               () => GameFacade.Rehydrate(Fresh, save.Replay!, save.Log, save.EngineBuildId, 1)]
            : [() => GameFacade.FromSnapshot(save, FreshFacade),
               () => GameFacade.Rehydrate(FreshFacade, 12, save.Log, save.EngineBuildId, 1)];
        foreach (var restore in entries)
            await restore.Should().ThrowAsync<InvalidOperationException>().WithMessage(GameSnapshot.DifferentVersionMessage);
        called.Should().BeFalse();
    }

    /// <summary>A token or a spell made in play must not take the id of a player or a card of the decks.</summary>
    [Fact]
    public async Task ARunNeverRepeatsTheBuildsIds()
    {
        using var original = new Seated();
        using (DeterministicIdScope.Push(new DeterministicIdSource(83)))
        {
            original.Take(GameFacade.Create(Table(2)));
            await original.Facade.StartFullGameAsync(0, maxTurns: 3, rng: new GameRandom(12));
        }
        var save = await original.SaveAtThePrompt();
        var forged = save with { Replay = save.Replay! with { RunIds = save.Replay.BuildIds } };
        Func<Task> restore = () => GameFacade.FromSnapshot(forged, () => GameFacade.Create(Table(2)));
        await restore.Should().ThrowAsync<InvalidOperationException>().WithMessage("This save was made from a different game setup.");

        // Started with the seed of the scope it was built in, after that scope is gone: the run goes on from the build.
        var scoped = new DeterministicIdSource(12);
        async Task<Seated> Start(IDeterministicIdSource? idSource)
        {
            var game = new Seated();
            using (DeterministicIdScope.Push(scoped))
                game.Take(GameFacade.Create(Table(2)));
            await game.Facade.StartFullGameAsync(0, maxTurns: 3, rng: new GameRandom(12), idSource: idSource);
            await game.Pending();
            return game;
        }
        using var continued = await Start(null);
        var replay = (await continued.SaveAtThePrompt()).Replay!;
        var built = scoped.LiveCursor!.Value.Counter;
        replay.RunIds.Should().Be(new IdCursor(12, built));
        continued.Facade.Game.IdSource!.NextId().Should().Be(DeterministicIdSource.Compose(12, built + 1));

        using var rewound = await Start(new DeterministicIdSource(12));
        rewound.Facade.Invoking(game => game.SaveSnapshot()).Should().Throw<InvalidOperationException>()
            .WithMessage("*cannot be saved for replay*");
    }

    /// <summary>Not started, in the sequence an unstarted game's recipe would otherwise begin (seed 0).</summary>
    [Fact]
    public async Task AnUnstartedGameIsRestoredWithIdsPastItsBuild()
    {
        GameSnapshot save;
        using (DeterministicIdScope.Push(new DeterministicIdSource(0)))
        using (var waiting = GameFacade.Create(Table(2)))
            save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(waiting.SaveSnapshot()))!;

        using var restored = new Seated();
        await GameFacade.FromSnapshot(save, () => GameFacade.Create(Table(2)), restored.Watch).WaitAsync(HangGuard.Bound);
        restored.Facade.Seats.Select(seat => seat.Id).Should().Equal(save.SeatIds!);
        save.Replay!.RunIds!.Counter.Should().BeGreaterThanOrEqualTo(42, "two players and forty cards have ids");
    }

    [Theory]
    [InlineData("before decks")]
    [InlineData("after decks")]
    [InlineData("prebuilt")]
    [InlineData("swap duplicate prints")]
    [InlineData("swap sideboard copies")]
    [InlineData("different start rules")]
    [InlineData("different clock")]
    public async Task PrivateRestoreRequiresTheOriginalShellIdentitiesAndConstructionCursor(string change)
    {
        static GameSetup Setup() => new(Names.Take(2).Select(name => new SeatSetup(name,
            Enumerable.Range(0, 20).Select(_ => (ICard)new Land("Plains")).ToArray(),
            new ICard[] { new Land("Island"), new Land("Island") })).ToArray(), null, new GameOptions());
        var prebuilt = Setup();
        using var game = new Seated();
        game.Take(GameFacade.CreatePrivate(Setup));
        await game.Facade.StartFullGameAsync(maxTurns: 2);
        var save = await game.SaveAtThePrompt();
        var builds = 0;
        GameSetup Fresh()
        {
            if (change == "before decks") _ = new Land("unused shell");
            var setup = change == "prebuilt" ? prebuilt : Setup();
            if (change == "after decks") _ = new Land("unused shell");
            if (change == "swap duplicate prints") Array.Reverse((ICard[])setup.Seats[0].Deck, 0, 2);
            if (change == "swap sideboard copies") Array.Reverse((ICard[])setup.Seats[0].Sideboard!);
            if (change == "different start rules") setup = setup with { Options = setup.Options with { StartRules = StartRules.Multiplayer } };
            if (change == "different clock")
            {
                var clock = new LogicalClock();
                clock.NextOrder();
                setup = setup with { Clock = clock };
            }
            return setup with { Options = setup.Options with { Observers = [new BuildCounter(() => builds++)] } };
        }

        Func<Task> restore = async () =>
        {
            using var restored = await GameFacade.FromSnapshot(save, Fresh).WaitAsync(HangGuard.Bound);
        };
        Func<Task> rehydrate = async () =>
        {
            using var restored = await GameFacade.Rehydrate(Fresh, save.Replay!, save.Log, save.EngineBuildId,
                save.StartingSeat!.Value).WaitAsync(HangGuard.Bound);
        };
        foreach (var attempt in new[] { restore, rehydrate })
            await RefusesOtherSetup(attempt, save.Replay!);
        builds.Should().Be(0);
    }

    private sealed class BuildCounter(Action built) : IGameObserver
    {
        public void Attach(Majik.Core.Game.Game game) => built();
    }

    [Fact]
    public async Task PrivateRestoreVerifiesTheCursorAfterTheBuilderRuns()
    {
        using var game = new Seated();
        game.Take(GameFacade.CreatePrivate(() => Table(2)));
        await game.Facade.StartFullGameAsync(maxTurns: 2);
        var save = await game.SaveAtThePrompt();
        GameSetup Fresh() => Table(2) with
        {
            Options = new GameOptions { Observers = [new BuildCounter(() => DeterministicIdScope.NewId())] },
        };

        static void BeforeStart(GameFacade _) => throw new Exception("The replay reached the game start.");
        Func<Task> restore = () => GameFacade.FromSnapshot(save, Fresh, BeforeStart);
        Func<Task> rehydrate = () => GameFacade.Rehydrate(Fresh, save.Replay!, save.Log, save.EngineBuildId,
            save.StartingSeat!.Value, BeforeStart);
        foreach (var attempt in new[] { restore, rehydrate })
            await RefusesOtherSetup(attempt, save.Replay!);
    }

    private static async Task RefusesOtherSetup(Func<Task> attempt, ReplayRecipe recipe)
    {
        var failure = await Record.ExceptionAsync(attempt);
        Assert.True(failure is InvalidOperationException { Message: "This save was made from a different game setup." },
            "The restore must use the setup refusal.");
        var details = failure!.ToString();
        Assert.False(details.Contains(recipe.Root!, StringComparison.Ordinal)
            || details.Contains(recipe.Setup!, StringComparison.Ordinal), "The refusal included trusted recipe data.");
    }

    [Fact]
    public async Task TheRootIsOnlyInTheSave()
    {
        var root = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        using var game = new Seated();
        game.Take(GameFacade.CreatePrivate(() => Table(2), PrivateGameRandomness.FromRoot(root)));
        var seen = new List<string>();
        using var events = game.Facade.SubscribeEnvelopes(e => seen.Add(JsonSerializer.Serialize(e)));
        await game.Facade.StartFullGameAsync(maxTurns: 2);
        await game.Play(12);
        var saved = await game.SaveAtThePrompt();

        var secret = Convert.ToBase64String(root);
        var json = JsonSerializer.Serialize(saved);
        json.Should().Contain(JsonEncodedText.Encode(secret).ToString());
        seen.AddRange(game.Prompts.Select(p => JsonSerializer.Serialize(p)));
        seen.Add(JsonSerializer.Serialize(saved.State));
        seen.AddRange(game.Facade.Seats.Select(s => JsonSerializer.Serialize(game.Facade.GetStateFor(s.Id))));
        seen.Add(saved.ToString());
        seen.Add(saved.Replay!.ToString());
        seen.Should().HaveCountGreaterThan(20).And.NotContain(text => text.Contains(secret.TrimEnd('='))
            || text.Contains(Convert.ToHexString(root), StringComparison.OrdinalIgnoreCase));

        typeof(ReplayRecipe).GetProperties().Should().BeEmpty("no public member reads a recipe");
        typeof(ReplayRecipe).GetFields().Should().BeEmpty();
    }

    [Fact]
    public async Task AGameThatCannotBeMadeAgainRefusesToSave()
    {
        var prebuilt = new Land("Plains");
        using var foreign = GameFacade.CreatePrivate(() => Table(2) with
        {
            Seats = [Table(2).Seats[0] with { Deck = [prebuilt] }, Table(2).Seats[1]],
        });
        using var placed = GameFacade.CreatePrivate(() => Table(2));
        placed.Place(placed.Seats[0], new Land("Island"), ZoneType.Battlefield);
        using var sideboarded = GameFacade.CreatePrivate(() => Table(2));
        sideboarded.PopulateSideboard(sideboarded.Seats[0], [new Land("Island")]);
        var used = new GameRandom(5);
        used.Next(2);
        using var seeded = new Seated();
        seeded.Take(GameFacade.Create(Table(2)));
        await seeded.Facade.StartFullGameAsync(maxTurns: 1, rng: used);
        await seeded.Pending();

        foreach (var game in new[] { foreign, placed, sideboarded, seeded.Facade })
        {
            Action save = () => game.SaveSnapshot();
            save.Should().Throw<InvalidOperationException>().WithMessage("*cannot be saved for replay*");
        }
    }

    // -----------------------------------------------------------------------

    /// <summary>Decks of basic lands, every card named for its seat and place, so an order says which.</summary>
    private static GameSetup Table(int seats, int deck = 20, int first = 0) => new(
        Enumerable.Range(0, seats).Select(i => new SeatSetup(Names[(i + first) % Names.Length],
            Enumerable.Range(0, deck).Select(n => (ICard)new Land($"{Names[i]} {n}")).ToList())).ToList(),
        Cards: null, new GameOptions());

    /// <summary>Both games show the same now, and after each of the same answers: hands, libraries, ids, the
    /// whole state and the prompt. A mulligan among them shows the next shuffle (CR 103.5).</summary>
    private static async Task SameFromHereOn(Seated original, Seated restored, int commands)
    {
        for (var i = 0; ; i++)
        {
            var expected = await original.Pending();
            var actual = await restored.Pending(original.Prompts.Count);
            Text(actual).Should().Be(Text(expected));
            Zones(restored.Facade).Should().Equal(Zones(original.Facade));
            Text(restored.Facade.GetState()).Should().Be(Text(original.Facade.GetState()));
            if (i == commands) return;
            var answer = original.Answer(expected);
            restored.Mulligans.UnionWith(original.Mulligans);
            await original.Submit(answer);
            await restored.Submit(answer);
        }
    }

    private static List<string> Zones(GameFacade game) => game.Seats
        .SelectMany(seat => new[] { ZoneType.Hand, ZoneType.Library, ZoneType.Battlefield, ZoneType.Graveyard }
            .Select(zone => $"{seat.Name} {zone}: "
                + string.Join(", ", seat.Zones.GetZone(zone).GetCards().Select(c => $"{c.Name} {c.InstanceId}"))))
        .ToList();

    /// <summary>The value without what names this copy of the game rather than the game.</summary>
    private static string Text<T>(T value)
    {
        var node = JsonSerializer.SerializeToNode(value)!;
        Strip(node);
        return node.ToJsonString();

        static void Strip(JsonNode? node)
        {
            if (node is JsonObject obj)
            {
                obj.Remove("GameId");
                obj.Remove("Seq");
                foreach (var property in obj) Strip(property.Value);
            }
            else if (node is JsonArray array)
            {
                foreach (var item in array) Strip(item);
            }
        }
    }

    /// <summary>A facade and the prompts it has raised.</summary>
    private sealed class Seated : IDisposable
    {
        private readonly Channel<PromptDto> _raised = Channel.CreateUnbounded<PromptDto>();
        private IDisposable? _subscription;

        public GameFacade Facade { get; private set; } = null!;
        public List<PromptDto> Prompts { get; } = [];
        public HashSet<Guid> Mulligans { get; } = [];
        private int _answered;

        public void Take(GameFacade facade) => Watch(facade);

        public void Watch(GameFacade facade)
        {
            Facade = facade;
            _subscription = facade.SubscribePrompts(p => _raised.Writer.TryWrite(p));
        }

        /// <summary>The prompt not yet answered; <paramref name="raised"/> is how many to have seen.</summary>
        public async Task<PromptDto> Pending(int? raised = null)
        {
            while (Prompts.Count < (raised ?? _answered + 1))
                Prompts.Add(await _raised.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound));
            _answered = Prompts.Count - 1;
            return Prompts[^1];
        }

        public async Task<GameSnapshot> SaveAtThePrompt()
        {
            await Pending();
            return JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Facade.SaveSnapshot()))!;
        }

        public Task Submit(GameCommand command)
        {
            var pending = Prompts[^1].PlayerId;
            _answered = Prompts.Count;
            return Facade.SubmitAsync(command with { PlayerId = pending }).WaitAsync(HangGuard.Bound);
        }

        /// <summary>One mulligan each, lands and spells as they can be played, everything attacks.</summary>
        public GameCommand Answer(PromptDto prompt)
        {
            if (prompt.ExpectedKinds.Contains(nameof(MulliganCommand)))
                return new MulliganCommand(Keep: !Mulligans.Add(prompt.PlayerId));
            var seat = Facade.Seats.Single(s => s.Id == prompt.PlayerId);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                return new ChooseTargetsCommand([prompt.PlayerCandidates!.First(c => c.Id != prompt.PlayerId).Id]);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                return new ChooseManaCommand([]);
            if (prompt.LegalActions is { PlayableLandIds: [var land, ..] })
                return new PlayLandCommand(land);
            if (prompt.LegalActions is { CastableCardIds: [var card, ..] })
                return LiveTable.Cast(seat.Zones.Hand.GetCards().Single(c => c.InstanceId == card));
            // The newest candidate, so that a copy copies the copy before it.
            if (prompt.ChoiceView is { Kind: "PickOne", Conflicts: null } && prompt.Candidates is [.., var newest])
                return new ChoiceCommand("PickOne", [newest.InstanceId]);
            return SnapshotReplayTests.NextCommand(Facade, prompt);
        }

        public async Task Play(int commands)
        {
            for (var i = 0; i < commands; i++) await Submit(Answer(await Pending()));
        }

        public void Dispose()
        {
            _subscription?.Dispose();
            Facade?.Dispose();
        }
    }
}
