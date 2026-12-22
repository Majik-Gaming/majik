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
/// abilities and one saved after they are back are rebuilt with the same offers and the same state. The same for
/// a permission (CR 305.1): Ramunap Excavator's land in the graveyard, offered only while it has its ability.
/// </summary>
public sealed class LostRestrictionReplayTests
{
    private const string Trickster = "Merfolk Trickster", Teeg = "Gaddock Teeg", Spell = "Concentrate";
    private const string Excavator = "Ramunap Excavator", Land = "Forest";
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

        internal Guid? Target { get; set; }

        internal bool OffersLand => facade.Alice.Zones.Graveyard.CardsView
            .Any(c => Prompt.LegalActions!.PlayableLandIds.Contains(c.InstanceId));

        internal Guid OwnId(string name) => Id(facade.Alice, name);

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
            Prompt.TargetsView is not null ? new ChooseTargetsCommand([Target ?? Id(facade.Bob, Teeg)])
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

        // Alice passes, the opponent casts with priority, and the game is played on until Alice may act again.
        internal async Task OpponentCastsAsync(string name)
        {
            while (Prompt.PlayerId != facade.Bob.Id || Prompt.LegalActions is null) await PlainAsync();
            await AnswerAsync(new CastSpellCommand(Id(facade.Bob, name, ZoneType.Hand), [], null, null));
            while (!(AliceMain)) await PlainAsync();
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

    private static GameFacade PermissionPosition()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        return LiveTable.Create(
            new Seat(Battlefield: [Excavator], Graveyard: [Land]),
            new Seat(Hand: [Trickster], Battlefield: ["Island", "Island"])).Facade;
    }

    [Fact]
    public async Task AGameSavedWhileAPermissionIsLost_AndAfterItIsBack_IsRebuiltWithTheSameOffers()
    {
        using var facade = PermissionPosition();
        var live = Watch(facade, out var subscription);
        using var _ = subscription;
        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 4, rng: new GameRandom(Seed));
        await live.NextAsync();
        while (!live.AliceMain) await live.PlainAsync();
        Assert.True(live.OffersLand, "the Excavator permits the land in the graveyard");

        live.Target = live.OwnId(Excavator);
        await live.OpponentCastsAsync(Trickster);
        Assert.False(live.OffersLand, "the Excavator has no abilities");

        Table? again = null;
        IDisposable? replayed = null;
        var blank = Save(facade);
        using (var replay = await GameFacade.FromSnapshot(blank, PermissionPosition,
            rebuilt => again = Watch(rebuilt, out replayed)).WaitAsync(HangGuard.Bound))
        {
            using var __ = replayed;
            await again!.LastAsync();
            Assert.Equal(live.State(), again.State());
            Assert.False(again.OffersLand);
            do await again.PlainAsync(); while (!again.AliceMain);
            Assert.True(again.OffersLand, "it has its ability back on the next turn");
        }

        do await live.PlainAsync(); while (!live.AliceMain);
        Assert.True(live.OffersLand);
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
