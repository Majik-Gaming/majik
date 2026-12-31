using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"From a single graveyard" as a client sees it at four seats: Rag Dealer (up to three) and Rats' Feast (X).
/// CR 601.2c, 601.2b, 115.1.</summary>
public sealed class SingleGraveyardPromptsAtFourSeatsTests
{
    private const int Seed = 7521;

    private static GameFacade Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        return LiveTable.Create(
            new Seat(Hand: ["Rats' Feast"], Battlefield: ["Rag Dealer", .. Enumerable.Repeat("Swamp", 9)], Graveyard: Bears(1)),
            new Seat(Graveyard: Bears(2)), new Seat(Graveyard: Bears(3)), new Seat(Graveyard: Bears(4))).Facade;

        static string[] Bears(int count) => Enumerable.Repeat("Grizzly Bears", count).ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task RatsFeastOffersAnXOneGraveyardCanFill(int x)
    {
        await using var table = await Table.StartAsync("Rats' Feast");
        var game = table.Game;
        Assert.Equal((0, 4), (table.Prompt.MinX, table.Prompt.MaxX));
        await table.Answer(new ChooseXCommand(x));
        if (x > 0)
        {
            AssertOwners(table, game.Seats.Where(seat => seat.Zones.Graveyard.Count >= x).Select(seat => seat.Id));
            if (x == 3) await table.Refused(new ChooseTargetsCommand([.. table.Cards(3, 2), .. table.Cards(2, 1)]), "one graveyard");
            await table.Refused(new ChooseTargetsCommand(table.Cards(3, x - 1)), "at least");
            await table.Answer(new ChooseTargetsCommand(table.Cards(3, x)));
        }
        await table.PayAndResolve();
        Assert.Equal([2, 2, 3, 4 - x], game.Seats.Select(seat => seat.Zones.Graveyard.Count));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task RagDealerIsReplayedFromItsOpenPrompt(int chosen)
    {
        await using var table = await Table.StartAsync("Rag Dealer");
        Assert.True(table.Prompt.TargetsView!.SameGraveyard);
        AssertOwners(table, table.Game.Seats.Select(seat => seat.Id));
        await table.Refused(new ChooseTargetsCommand([.. table.Cards(2, 1), .. table.Cards(3, 1)]), "one graveyard");

        await using var replay = await table.Reload();
        Assert.True(replay.Prompt.TargetsView!.SameGraveyard);
        var targets = table.Cards(2, chosen);
        foreach (var each in new[] { table, replay })
        {
            await each.Answer(new ChooseTargetsCommand(targets));
            await each.PayAndResolve();
            Assert.Equal([1, 2, 3 - chosen, 4], each.Game.Seats.Select(seat => seat.Zones.Graveyard.Count));
        }
        Assert.Equal(table.Fingerprint(), replay.Fingerprint());
    }

    [Fact]
    public async Task RatsFeastIsReplayedFromTheStack()
    {
        await using var table = await Table.StartAsync("Rats' Feast");
        await table.Answer(new ChooseXCommand(2));
        await table.Answer(new ChooseTargetsCommand(table.Cards(2, 2)));
        await table.Pay();
        Assert.False(table.Game.LiveStack.IsEmpty);

        await using var replay = await table.Reload();
        Assert.False(replay.Game.LiveStack.IsEmpty);
        foreach (var each in new[] { table, replay })
        {
            await each.PayAndResolve();
            Assert.Equal([2, 2, 1, 4], each.Game.Seats.Select(seat => seat.Zones.Graveyard.Count));
        }
        Assert.Equal(table.Fingerprint(), replay.Fingerprint());
    }

    [Fact]
    public async Task RagDealerIsTakenBackFromTheOpenPrompt()
    {
        await using var table = await Table.StartAsync("Rag Dealer");
        await table.Answer(new CancelCastCommand());

        Assert.True(table.Game.LiveStack.IsEmpty);
        Assert.False(((Permanent)table.Source).IsTapped);
        Assert.Contains(nameof(PassPriorityCommand), table.Prompt.ExpectedKinds);
    }

    /// <summary>CR 800.4a: the cards of a player who leaves are gone from the open prompt.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task APlayerWhoConcedesTakesTheirCardsOutOfTheOpenPrompt(int seat)
    {
        await using var table = await Table.StartAsync("Rag Dealer");
        var gone = table.Game.Seats[seat].Id;
        await table.Game.ConcedeAsync(gone).WaitAsync(HangGuard.Bound);
        await table.Next();

        AssertOwners(table, table.Game.Seats.Select(player => player.Id).Where(id => id != gone));
        await table.Answer(new ChooseTargetsCommand(table.Cards(1, 2)));
        await table.PayAndResolve();
        Assert.Empty(table.Game.Seats[1].Zones.Graveyard.CardsView);
    }

    private static void AssertOwners(Table table, IEnumerable<Guid> owners) =>
        Assert.Equal(owners.Order(), table.Prompt.Candidates!.Select(card => card.OwnerId!.Value).Distinct().Order());

    private sealed class Table(GameFacade game) : IAsyncDisposable
    {
        private readonly Channel<PromptDto> _prompts = Channel.CreateUnbounded<PromptDto>();

        public GameFacade Game { get; } = game;
        public PromptDto Prompt { get; private set; } = null!;
        public ICard Source { get; private set; } = null!;

        public static async Task<Table> StartAsync(string name)
        {
            var table = new Table(Position());
            var game = table.Game;
            game.SubscribePrompts(prompt => table._prompts.Writer.TryWrite(prompt));
            await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
            await table.Next();
            var spell = name == "Rats' Feast";
            table.Source = (spell ? game.Alice.Zones.Hand.CardsView : game.Alice.Zones.Battlefield.CardsView).Single(card => card.Name == name);
            var id = table.Source.InstanceId;
            while (true)
            {
                var offer = table.Prompt.LegalActions;
                if (spell && offer?.CastableCardIds.Contains(id) == true)
                {
                    await table.Answer(LiveTable.Cast(table.Source));
                    return table;
                }
                if (!spell && offer?.ActivatableAbilities.FirstOrDefault(ability => ability.PermanentInstanceId == id) is { } ability)
                {
                    await table.Answer(new ActivateAbilityCommand(id, ability.AbilityId));
                    return table;
                }
                await table.Answer(SnapshotReplayTests.NextCommand(game, table.Prompt));
            }
        }

        public async Task<Table> Reload()
        {
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Game.SaveSnapshot()))!;
            var prompts = Channel.CreateUnbounded<PromptDto>();
            var table = new Table(await GameFacade.FromSnapshot(saved, Position,
                loaded => loaded.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound));
            table.Prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var later)) table.Prompt = later;
            table.Game.SubscribePrompts(prompt => table._prompts.Writer.TryWrite(prompt));
            return table;
        }

        public Guid[] Cards(int seat, int count) =>
            Game.Seats[seat].Zones.Graveyard.CardsView.Take(count).Select(card => card.InstanceId).ToArray();

        public async Task Next() => Prompt = await _prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        public async Task Answer(GameCommand command)
        {
            await Game.SubmitAsync(command with { PlayerId = Prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            await Next();
        }

        /// <summary>The answer is refused in words and the same prompt still takes the next one.</summary>
        public async Task Refused(GameCommand command, string why)
        {
            var refusal = await Assert.ThrowsAnyAsync<Exception>(() =>
                Game.SubmitAsync(command with { PlayerId = Prompt.PlayerId }).WaitAsync(HangGuard.Bound));
            Assert.Contains(why, refusal.Message);
        }

        public async Task Pay()
        {
            if (Prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) await Answer(new ChooseManaCommand([]));
        }

        public async Task PayAndResolve()
        {
            await Pay();
            while (!Game.LiveStack.IsEmpty) await Answer(new PassPriorityCommand());
        }

        public string Fingerprint() => StateFingerprint.Of(Game.Seats, Game.LiveStack, Game.Triggers.PendingCount);

        public ValueTask DisposeAsync()
        {
            Game.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
