using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class PrivateGameThroughFacadeTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task SameRandomChoicesWithDifferentIdentityKeys(int seats)
    {
        var first = await Play(seats, 1);
        var second = await Play(seats, 2);
        var repeat = await Play(seats, 1);

        second.Play.Should().Equal(first.Play);
        first.WireIds.Should().HaveCountGreaterThan(30);
        second.WireIds.Should().HaveCount(first.WireIds.Count);
        second.WireIds.Intersect(first.WireIds).Should().BeEmpty();
        repeat.Play.Should().Equal(first.Play);
        repeat.WireIds.Should().Equal(first.WireIds);
    }

    [Fact]
    public async Task ForksKeepTheirOwnSourcesAndCursor()
    {
        using var live = GameFacade.CreatePrivate(() => FacadeSeats.Table(2), Recipe());
        using var control = GameFacade.CreatePrivate(() => FacadeSeats.Table(2), Recipe());

        var liveIds = live.Game.IdSource;
        var clock = ((LogicalClock)live.Game.Clock).Now;
        var logCount = live.Log.Count;
        Task<GameRandom>? agentProbe = null;
        for (var i = 0; i < 100; i++)
        {
            using var scope = live.Game.EnterScope();
            var sandbox = SandboxGame.From(live.Seats, new GameRandom(8), clone =>
            {
                DeterministicIdScope.Current.Should().NotBeSameAs(liveIds);
                GameRandomRegistry.ForOrder(clone).Seed.Should().Be(8);
                agentProbe ??= Task.Run(() => GameRandomRegistry.ForOrder(clone));
                return new ScriptedAgent();
            }, live.LiveStack);
            var copy = sandbox.Game;
            copy.UsesPrivateRandomness.Should().BeFalse();
            var ids = (KeyedIdSource)copy.CopyIdSource!;
            ids.Should().NotBeSameAs(liveIds);
            ids.NextId();
            var expected = ids.ForACopy();
            var (child, _) = GameBuilder.BuildCopy(copy.Players);
            var next = expected.NextId();
            ids.NextId().Should().Be(next, "the child must leave its parent cursor alone");
            var (laterChild, _) = GameBuilder.BuildCopy(copy.Players);
            child.CopyIdSource!.NextId();
            laterChild.CopyIdSource!.NextId().Should().Be(child.CopyIdSource.NextId());
            child.UsesPrivateRandomness.Should().BeFalse();
            using (child.EnterScope())
            {
                Action draw = () => GameRandomRegistry.ForOrder(child.Players[0]).Next(20);
                draw.Should().Throw<InvalidOperationException>();
            }
            if (i == 0)
            {
                var (prepared, _) = GameBuilder.BuildCopy(live.Seats);
                var names = SeatCanonicalForm.Apply(prepared);
                names.Should().ContainKey(live.Seats[0].Id);
                using var canonicalScope = prepared.EnterScope();
                names.Values.Should().NotContain(DeterministicIdScope.NewId());
            }
        }

        ((LogicalClock)live.Game.Clock).Now.Should().Be(clock);
        live.Log.Count.Should().Be(logCount);
        (await agentProbe!).Seed.Should().Be(8);
        liveIds!.NextId().Should().Be(control.Game.IdSource!.NextId());
        (Guid[] Library, int Public, int Choice) Continue(GameFacade table)
        {
            using var scope = table.Game.EnterScope();
            LibraryShuffle.ShuffleLibrary(table.Alice, "test");
            return (Ids(table.Alice), GameRandomRegistry.ForPublic(table.Alice).Next(1000),
                GameRandomRegistry.ForChoice(table.Alice).Next(1000));
        }
        var compared = Continue(control);
        var continued = Continue(live);
        continued.Library.Should().Equal(compared.Library);
        continued.Public.Should().Be(compared.Public);
        continued.Choice.Should().Be(compared.Choice);
    }

    [Fact]
    public void OptInRegistryBindsSourcesBeforeTheSetupCanBuildCards()
    {
        var registry = new GameRegistry();
        var outer = new DeterministicIdSource(11);
        using var scope = DeterministicIdScope.Push(outer);
        IDeterministicIdSource? duringBuild = null;
        Land? sideboard = null;
        var game = registry.CreatePrivate(() =>
        {
            duringBuild = DeterministicIdScope.Current;
            var setup = FacadeSeats.Table(2);
            sideboard = new Land("Mountain");
            return setup with
            {
                Seats = [setup.Seats[0] with { Sideboard = [sideboard] }, setup.Seats[1]],
                RandomizeSeating = true,
            };
        });
        try
        {
            registry.Get(game.GameId).Should().BeSameAs(game);
            duringBuild.Should().BeOfType<KeyedIdSource>().And.BeSameAs(game.Game.IdSource);
            DeterministicIdScope.Current.Should().BeSameAs(outer);
            game.Game.PlayersAsSetUp[0].Zones.Sideboard.CardsView.Single().Should().BeSameAs(sideboard);
            using (game.Game.EnterScope())
            {
                Action noPurpose = () => GameRandomRegistry.Get(game.Alice);
                Action noSeat = () => GameRandomRegistry.ForOrder(null);
                Action noDefault = () => _ = GameRandomRegistry.Default;
                noPurpose.Should().Throw<InvalidOperationException>();
                noSeat.Should().Throw<InvalidOperationException>();
                noDefault.Should().Throw<InvalidOperationException>();
                GameRandomRegistry.ForOrder(game.Alice).Should().NotBeSameAs(GameRandomRegistry.ForOrder(game.Bob));
                GameRandomRegistry.ForPublic(game.Alice).Should().BeSameAs(GameRandomRegistry.ForPublic(game.Bob));
            }

            using (game.Game.EnterRegistryScope())
            {
                Action mintWithoutBoundIds = () => DeterministicIdScope.NewId();
                mintWithoutBoundIds.Should().Throw<InvalidOperationException>();
            }
            Action weakStart = () => game.StartFullGameAsync(rng: new GameRandom(0));
            weakStart.Should().Throw<InvalidOperationException>();
            Action save = () => game.SaveSnapshot();
            save.Should().Throw<InvalidOperationException>();
        }
        finally
        {
            registry.Remove(game.GameId);
        }
    }

    [Fact]
    public async Task APrivateGameWithAnUnboundSeatFailsBeforeItsOpeningDraw()
    {
        using var game = GameFacade.CreatePrivate(() => FacadeSeats.Table(2), Recipe());
        var opening = Ids(game.Alice);
        var store = game.Services.Registries.Randoms;
        store.PrivateSeats!.Remove(game.Alice);
        using var outer = GameRandomRegistry.PushScope();
        var fallback = new GameRandom(13);
        GameRandomRegistry.SetDefault(fallback);

        Func<Task> start = () => game.StartPrivateGameAsync(firstPlayerSlot: 0);
        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage("*no bound source*");
        Ids(game.Alice).Should().Equal(opening);
        fallback.Next(100).Should().Be(new GameRandom(13).Next(100));
    }

    [Fact]
    public async Task ChangingOneOpeningKeyKeepsOtherSeatsAndTheStarter()
    {
        var baseline = await Opening(changeKey: false);
        var changed = await Opening(changeKey: true);
        changed.Starter.Should().Be(baseline.Starter);
        changed.Alice.Should().NotEqual(baseline.Alice);
        changed.Bob.Should().Equal(baseline.Bob);
        changed.OtherPurposes.Should().Equal(baseline.OtherPurposes);

        static async Task<(string Starter, Guid[] Alice, Guid[] Bob, int[] OtherPurposes)> Opening(bool changeKey)
        {
            var table = LiveTable.CreatePrivate(Recipe(), Recipe().GetIds(), new Seat(), new Seat());
            using var facade = table.Facade;
            table.KeepOpeningHands = true;
            var sources = facade.Services.Registries.Randoms.PrivateSeats!;
            if (changeKey)
                sources[table.Alice] = sources[table.Alice] with { Opening = new(new KeyedGameRandom(new byte[32])) };

            var preview = facade.PreviewPrivateFirstPlayerSlot();
            await table.RunAsync(_ => null, firstPlayerSlot: null);
            table.Problems.Should().BeEmpty();
            var game = await facade.FullGameTask!;
            game.StartingPlayer.Should().BeSameAs(facade.Seats[preview]);
            using var scope = facade.Game.EnterScope();
            return (game.StartingPlayer!.Name, Ids(table.Alice), Ids(table.Bob),
                [GameRandomRegistry.ForChoice(table.Alice).Next(1000),
                 GameRandomRegistry.ForOrder(table.Alice).Next(1000),
                 GameRandomRegistry.ForLibrary(table.Alice).Next(1000),
                 GameRandomRegistry.ForPublic(table.Alice).Next(1000)]);
        }
    }

    private static PrivateGameRandomness Recipe() => PrivateGameRandomness.FromRoot(new byte[32]);

    private static Guid[] Ids(Player player) =>
        player.Zones.Library.GetCards().Select(c => c.InstanceId).ToArray();

    private static async Task<(List<string> Play, List<Guid> WireIds)> Play(int seats, byte key)
    {
        string[] deck = ["Plains", "Island", "Swamp", "Mountain", "Forest"];
        var position = Enumerable.Range(0, seats).Select(_ => new Seat(
            Library: [.. deck, .. deck, .. deck], Wastes: 10)).ToArray();
        position[0] = position[0] with
        {
            Hand = ["Lightning Bolt"],
            Battlefield = ["Mountain", "Forest", "Forest", "Young Pyromancer", "Grist, the Hunger Tide", "Evolving Wilds", "Abhorrent Oculus"],
        };
        var table = LiveTable.CreatePrivate(Recipe(), new KeyedIdSource(Enumerable.Repeat(key, 32).ToArray()), position);
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var viewer = table.Alice.Id;
        var occurrence = facade.Game.PlayersAsSetUp
            .SelectMany(seat => new[] { ZoneType.Hand, ZoneType.Library, ZoneType.Battlefield }
                .SelectMany(zone => seat.Zones.GetZone(zone).GetCards()))
            .Select((card, index) => (card.InstanceId, index))
            .ToDictionary(slot => slot.InstanceId, slot => slot.index);
        var play = new List<string>();
        var wire = new List<Guid>();
        var mulligan = true;
        table.KeepHand = p => p.PlayerId != table.Bob.Id || !TakeMulligan();
        bool TakeMulligan()
        {
            var take = mulligan;
            mulligan = false;
            return take;
        }

        using var events = facade.SubscribeEnvelopes(e =>
        {
            var seen = e.PerPlayer is null ? e.Public : e.PerPlayer[viewer];
            play.Add(seen.Type);
            Capture(seen.Payload);
        });
        table.Observe = p =>
        {
            if (p.PlayerId != viewer) return;
            play.Add(string.Join(",", p.ExpectedKinds));
            Capture(JsonSerializer.SerializeToElement(p));
            Capture(JsonSerializer.SerializeToElement(facade.GetStateFor(viewer)));
            foreach (var seat in facade.Game.PlayersAsSetUp)
                play.AddRange(new[] { ZoneType.Hand, ZoneType.Library }.Select(zone =>
                    string.Join(",", seat.Zones.GetZone(zone).GetCards()
                        .Select(c => $"{c.Name}#{occurrence.GetValueOrDefault(c.InstanceId, -1)}"))));
        };

        var wilds = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Evolving Wilds");
        var grist = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grist, the Hunger Tide");
        using var foreignIds = DeterministicIdScope.Push(new DeterministicIdSource(41));
        await Task.Run(() => table.RunAsync(table.InMain(
            () => new ActivateAbilityCommand(wilds.InstanceId, wilds.Abilities.OfType<ActivatedAbility>().Single().Id),
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Lightning Bolt")),
            () => new ActivateLoyaltyAbilityCommand(grist.InstanceId, grist.Abilities.OfType<LoyaltyAbility>().First().Id)), maxTurns: 2));
        table.Problems.Should().BeEmpty();
        table.Prompts.Should().Contain(p => p.LibraryView != null);
        var faceDown = table.Alice.Zones.Battlefield.GetCards().OfType<ManifestedCreature>().Single();
        var alias = facade.GetStateFor(table.Bob.Id)!.Players.Single(p => p.Id == viewer)
            .Battlefield.Cards.Single(c => c.IsFaceDown);
        alias.InstanceId.Should().Be(faceDown.FaceDownId!.Value);
        alias.InstanceId.Should().NotBe(faceDown.UnderlyingCard.InstanceId);
        wire.Add(alias.InstanceId);
        var result = await facade.FullGameTask!;
        play.Add($"{result.TurnsPlayed}/{result.StartingPlayer?.Name}/{result.Winner?.Name}");
        foreach (var entry in facade.Log.Actions.Where(a => a.Command.PlayerId == viewer))
        {
            play.Add(entry.Command.GetType().Name);
            Capture(JsonSerializer.SerializeToElement(entry));
        }
        return (play, wire);

        void Capture(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in value.EnumerateObject())
                        if (property.Name is not ("GameId" or "gameId" or "EventId" or "eventId"))
                            Capture(property.Value);
                    break;
                case JsonValueKind.Array:
                    foreach (var item in value.EnumerateArray()) Capture(item);
                    break;
                case JsonValueKind.String:
                    if (value.TryGetGuid(out var id) && id != Guid.Empty &&
                        !id.ToByteArray().AsSpan(8).SequenceEqual("MAJIKOPT"u8))
                        wire.Add(id);
                    break;
            }
        }
    }
}
