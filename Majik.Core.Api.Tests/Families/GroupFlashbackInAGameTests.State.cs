using System.Text.Json;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupFlashbackInAGameTests
{
    [Fact]
    public async Task ChangedObjectsLoseTheGrantAndTwoResolutionsShareTheSameCleanup()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var moved = game.Place(you, Instant, ZoneType.Graveyard);
        var stayed = game.Place(you, Instant, ZoneType.Graveyard);
        var before = moved.Ref;
        var first = await CastPast(game);
        await game.ResolveAsync();

        var late = game.Place(you, "Opt", ZoneType.Graveyard);
        game.Services.Zones.MoveCard(moved, ZoneType.Graveyard, ZoneType.Exile);
        game.Services.Zones.MoveCard(moved, ZoneType.Exile, ZoneType.Graveyard);
        Assert.NotEqual(before, moved.Ref);
        game.AddMana(you, "{1}{W}{U}");
        Assert.Empty(Offers(game, you, moved));
        Assert.Empty(Offers(game, you, late));
        Assert.Single(Offers(game, you, stayed));

        await CastPast(game);
        await game.ResolveAsync();
        Assert.Single(Offers(game, you, moved));
        Assert.Single(Offers(game, you, late));
        Assert.Single(Offers(game, you, stayed));
        game.AddMana(you, "{4}{R}");
        Assert.Equal([FlashbackOrigin.Printed, FlashbackOrigin.TemporaryMana], Origins(game, you, first));
        stayed.GrantRuntimeFlashback(PermittedCastPrice.WithoutPayingItsManaCost);
        Assert.Equal([FlashbackOrigin.TemporaryMana, FlashbackOrigin.TemporaryFree], Origins(game, you, stayed));
        await game.RunTurnAsync(you);
        game.SetTurn(you);
        game.AddMana(you, "{1}{W}{U}");
        Assert.Empty(Offers(game, you, moved));
        Assert.Empty(Offers(game, you, late));
        Assert.Equal([FlashbackOrigin.TemporaryFree], Origins(game, you, stayed));
    }

    [Fact]
    public async Task AFreeGrantAndAGrantedXKeepTheirOwnPricesAndTheCounteredSpellIsExiled()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var noMana = game.Place(you, "Ancestral Vision", ZoneType.Graveyard);
        var victim = game.Place(you, "Devil's Play", ZoneType.Graveyard);
        await CastPast(game);
        await game.ResolveAsync();
        game.AddMana(you, "{2}{R}");
        Assert.Empty(Offers(game, you, noMana));
        victim.GrantRuntimeFlashback(PermittedCastPrice.WithoutPayingItsManaCost);
        // With one red source, the printed triple-red route is unavailable.
        Assert.Equal([FlashbackOrigin.TemporaryMana, FlashbackOrigin.TemporaryFree], Origins(game, you, victim));
        var paid = Assert.Single(Offers(game, you, victim),
            cast => cast.AlternativeCost is FlashbackAlternativeCost { Origin: FlashbackOrigin.TemporaryMana });
        game.Script(you).QueueX(2);
        game.Script(you).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(you, paid));
        Assert.True(you.ManaPool.IsEmpty);
        var counter = game.Place(game.Carol, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Carol, "{U}{U}");
        Assert.True(await game.CastAsync(game.Carol, counter, game.Services.Stack.Top!));
        await game.ResolveAsync();
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Exile, victim.Zone);
    }

    [Fact]
    public async Task ACardDiscardedWhilePastInFlamesIsWaitingQualifies()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var discarded = game.Place(you, Instant, ZoneType.Hand);
        await CastPast(game);
        var response = game.Place(you, "Thrill of Possibility", ZoneType.Hand);
        game.AddMana(you, "{1}{R}");
        Assert.True(await game.CastAsync(you, response));
        Assert.Equal(ZoneType.Graveyard, discarded.Zone);
        await game.ResolveAsync();
        game.AddMana(you, "{1}{W}");
        await CastFromGraveyard(game, you, discarded, FlashbackOrigin.TemporaryMana);
    }

    [Fact]
    public async Task TheAdditionalCostStillHasToBePaid()
    {
        using var game = NewGame(2);
        var you = game.Alice;
        var rites = game.Place(you, "Village Rites", ZoneType.Graveyard);
        await CastPast(game);
        await game.ResolveAsync();
        game.AddMana(you, "{B}");
        Assert.Empty(Offers(game, you, rites));
        var bear = game.Place(you, "Grizzly Bears");
        await CastFromGraveyard(game, you, rites, FlashbackOrigin.TemporaryMana);
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Assert.Equal(2, you.Zones.Hand.Count);
    }

    [Fact]
    public async Task ADepartedCasterKeepsNoCardsAndDoesNotEndTheCopiersGrant()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var other = game.Carol;
        var ours = game.Place(you, Instant, ZoneType.Graveyard);
        var theirs = game.Place(other, Instant, ZoneType.Graveyard);
        await CastPast(game);
        var past = game.Services.Stack.Top!;
        game.AddMana(other, "{U}{U}");
        Assert.True(await game.CastAsync(other, game.Place(other, "Twincast", ZoneType.Hand), past));
        await game.ResolveAsync();
        game.Game.Leave(you, Game.LeaveReason.Conceded);
        Assert.DoesNotContain(ours, you.Zones.Graveyard.CardsView);
        game.AddMana(other, "{1}{W}");
        await CastFromGraveyard(game, other, theirs, FlashbackOrigin.TemporaryMana);
    }

    [Fact]
    public async Task SavedGamesAndNestedForksKeepTheCleanupBoundary()
    {
        const int seed = 8902;
        LiveTable Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: [Past], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Plains", "Plains", Lier],
                    Graveyard: [Instant]),
                new Seat(), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            table.Seed = seed;
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var live = Position();
        using var game = live.Facade;
        var spell = live.In(live.Alice, ZoneType.Hand, Past);
        var instant = Assert.IsAssignableFrom<Card>(live.In(live.Alice, ZoneType.Graveyard, Instant));
        var before = new ReplayPoint();
        var after = new ReplayPoint();
        await live.RunAsync(prompt =>
        {
            if (spell.Zone == ZoneType.Hand && prompt.LegalActions?.CastOptions?.Any(o => o.CardInstanceId == spell.InstanceId) == true)
                return LiveTable.Cast(spell);
            if (spell.Zone == ZoneType.Graveyard && prompt.LegalActions is not null)
            {
                if (game.Game.TurnNumber == 1) before.Take(game);
                else after.Take(game);
            }
            return null;
        }, maxTurns: 5);
        Assert.Empty(live.Problems);
        Assert.NotNull(before.Save);
        Assert.NotNull(after.Save);

        using var early = await Rebuild(before);
        using var late = await Rebuild(after);
        Assert.True(Find(early.Game).RuntimeFlashbackChargesItsManaCost);
        Assert.False(Find(late.Game).RuntimeFlashbackChargesItsManaCost);
        Assert.Equal(instant.Ref, Find(early.Game).Ref);
        Assert.Equal(instant.Ref, Find(late.Game).Ref);

        var fork = Fork(early.Game);
        var nested = Fork(fork.Game);
        var owner = nested.Game.PlayersAsSetUp[0];
        nested.Driver.SetPosition(owner, 1, StepStateType.PreCombatMain);
        Assert.True(Find(nested.Game).RuntimeFlashbackChargesItsManaCost);
        using (nested.Game.EnterScope())
        {
            var lier = Assert.Single(owner.Zones.Battlefield.CardsView, card => card.Name == Lier);
            nested.Game.Services.Zones.MoveCard(lier, ZoneType.Battlefield, ZoneType.Exile);
            Assert.Single(CastOptions.Granted(Find(nested.Game), owner, nested.Driver.ContextFor(owner)));
            await nested.Driver.RunTurnAsync(owner, 1);
            Assert.Empty(CastOptions.Granted(Find(nested.Game), owner, nested.Driver.ContextFor(owner)));
        }
        Assert.False(Find(nested.Game).RuntimeFlashbackChargesItsManaCost);
        Assert.True(Find(fork.Game).RuntimeFlashbackChargesItsManaCost);
        Assert.True(Find(early.Game).RuntimeFlashbackChargesItsManaCost);
        Assert.False(Find(Fork(late.Game).Game).RuntimeFlashbackChargesItsManaCost);

        static Card Find(Game.Game table) =>
            Assert.IsAssignableFrom<Card>(Assert.Single(table.PlayersAsSetUp[0].Zones.Graveyard.CardsView, card => card.Name == Instant));

        async Task<GameFacade> Rebuild(ReplayPoint point)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(point.Save))!;
            var rebuilt = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
            Assert.Equal(point.Fingerprint, ReplayPoint.Of(rebuilt));
            return rebuilt;
        }
    }

    [Fact]
    public async Task AGraveyardOfOneHundredCardsNeedsNoIdleOfferAllocation()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var yard = Enumerable.Range(0, 100).Select(_ => game.Place(you, Instant, ZoneType.Graveyard)).ToArray();
        var context = game.Context(you);
        int ReadAll()
        {
            var offers = 0;
            foreach (var card in yard) offers += CastOptions.Granted(card, you, context).Count();
            return offers;
        }

        for (var i = 0; i < 5; i++) ReadAll();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var idle = 0;
        for (var i = 0; i < 10; i++) idle += ReadAll();
        var idleBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.Equal(0, idle);
        Assert.Equal(0, idleBytes);

        await CastPast(game);
        await game.ResolveAsync();
        Assert.Equal(100, ReadAll());
        await game.RunTurnAsync(you);
        Assert.Equal(0, ReadAll());
    }

    private static SandboxGame Fork(Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(89), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private sealed class ReplayPoint
    {
        internal GameSnapshot? Save { get; private set; }
        internal string? Fingerprint { get; private set; }

        internal void Take(GameFacade game)
        {
            if (Save is not null) return;
            Save = game.SaveSnapshot();
            Fingerprint = Of(game);
        }

        internal static string Of(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
    }
}
