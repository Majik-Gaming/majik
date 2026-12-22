using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 601.3, 611.3a, 613.1f — through the facade: Gaddock Teeg stops Concentrate, Merfolk Trickster takes Teeg's
/// abilities for the turn and it may be cast, and the next turn it may not. A game saved while Teeg has no
/// abilities and one saved after they are back are rebuilt with the same offers and the same state.
/// </summary>
public sealed class LostRestrictionReplayTests
{
    private const string Trickster = "Merfolk Trickster", Teeg = "Gaddock Teeg", Spell = "Concentrate";
    private const int Seed = 6899;

    private static GameFacade Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        return LiveTable.Create(
            new Seat(Hand: [Trickster, Spell, Spell], Battlefield: Enumerable.Repeat("Island", 6).ToArray()),
            new Seat(Battlefield: [Teeg])).Facade;
    }

    private sealed class Table(GameFacade facade, Channel<PromptDto> prompts)
    {
        internal GameFacade Facade => facade;
        internal PromptDto Prompt { get; private set; } = null!;

        internal async Task NextAsync() => Prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        // Every prompt the replay went through is queued; the seat is waiting on the last.
        internal async Task LastAsync()
        {
            await NextAsync();
            while (prompts.Reader.TryRead(out var later)) Prompt = later;
        }

        internal async Task AnswerAsync(GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = Prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            await NextAsync();
        }

        internal Task PlainAsync() => AnswerAsync(
            Prompt.TargetsView is not null ? new ChooseTargetsCommand([Id(facade.Bob, Teeg)])
            : Prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
            : Prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)) ? new DeclareAttackersCommand([])
            : SnapshotReplayTests.NextCommand(facade, Prompt));

        internal bool AliceMain => Prompt.PlayerId == facade.Alice.Id && Prompt.LegalActions is not null
            && facade.LiveStack.IsEmpty && facade.GetState().ActivePlayerId == facade.Alice.Id
            && facade.GetState().Phase == nameof(StepStateType.PreCombatMain);

        internal bool Offers(string name) => facade.Alice.Zones.Hand.CardsView
            .Any(c => c.Name == name && Prompt.LegalActions!.CastableCardIds.Contains(c.InstanceId));

        internal async Task CastAsync(string name)
        {
            await AnswerAsync(new CastSpellCommand(Id(facade.Alice, name, ZoneType.Hand), [], null, null));
            while (!(Prompt.LegalActions is not null && Prompt.PlayerId == facade.Alice.Id && facade.LiveStack.IsEmpty))
                await PlainAsync();
        }

        internal string State() => StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);

        private static Guid Id(Majik.Core.Players.Player player, string name, ZoneType zone = ZoneType.Battlefield) =>
            player.Zones.GetZone(zone).GetCards().First(c => c.Name == name).InstanceId;
    }

    private static Table Watch(GameFacade facade, out IDisposable subscription)
    {
        var prompts = Channel.CreateUnbounded<PromptDto>();
        subscription = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        return new Table(facade, prompts);
    }

    private static GameSnapshot Save(GameFacade facade) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;

    [Fact]
    public async Task AGameSavedWhileTheRestrictionIsLost_AndAfterItIsBack_IsRebuiltWithTheSameOffers()
    {
        using var facade = Position();
        var live = Watch(facade, out var subscription);
        using var _ = subscription;
        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 4, rng: new GameRandom(Seed));
        await live.NextAsync();
        while (!live.AliceMain) await live.PlainAsync();
        Assert.False(live.Offers(Spell), "Teeg stops a noncreature spell of mana value 4");

        await live.CastAsync(Trickster);
        Assert.True(live.Offers(Spell), "Teeg has no abilities");
        var blank = Save(facade);
        await ContinueAsync(blank, live, async table =>
        {
            await table.CastAsync(Spell);
            Assert.False(table.Offers(Spell), "no mana is left");
            do await table.PlainAsync(); while (!table.AliceMain);
            Assert.False(table.Offers(Spell), "Teeg has its ability back");
        });

        await ContinueAsync(Save(facade), live, table =>
        {
            Assert.False(table.Offers(Spell));
            return Task.CompletedTask;
        });
    }

    // Plays the same on from the saved game and from the live one, and compares what they come to.
    private static async Task ContinueAsync(GameSnapshot saved, Table live, Func<Table, Task> play)
    {
        Table? again = null;
        IDisposable? subscription = null;
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => again = Watch(facade, out subscription)).WaitAsync(HangGuard.Bound);
        using var _ = subscription;
        await again!.LastAsync();
        Assert.Equal(live.State(), again.State());
        Assert.Equal(live.Offers(Spell), again.Offers(Spell));
        await play(again);
        await play(live);
        Assert.Equal(live.State(), again.State());
        Assert.Equal(live.Prompt.LegalActions!.CastableCardIds.Order(), again.Prompt.LegalActions!.CastableCardIds.Order());
    }
}
