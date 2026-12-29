using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5972, design check of 2026-12-15 — "When this creature dies, draw a card." as a definition's trigger
/// (<see cref="TriggerDef.DiesSelf"/>) is carried through a copy of the game, which is what the bot searches in: the firing is
/// there while it waits for the stack and while it is on it (CR 603.2, 603.3, 603.10a), for the controller it had when the
/// creature died (CR 603.3a, 109.5), once for each creature (CR 603.2c), and the copy shares nothing with the live game.
/// Each case is played live, and in a copy and a copy of that copy, with the firing waiting and stacked and with the stack
/// supplied to the copy or not (as the search does), on three seats with distinguishable libraries. The fixture is a test-built
/// definition so the record is proved apart from any card.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class DiesTriggerForkTests
{
    private const string Fixture = "Fixture Dier";

    private static Card Dier(Player owner, int cards = 1) => (Card)DefinitionBuild.Build(CardDefinition.Creature(Fixture, "", 2, 2)
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed(cards)))).Build(), owner);

    private static Permanent Put(TestGame game, Player owner) => (Permanent)game.Place(owner, Dier(owner));

    private static void Steal(TestGame game, Permanent card, Player by) => game.Services.Effects.Register(ControlEffects.Gain(card, by));

    private static void Kill(TestGame game, params Permanent[] cards)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. cards.Select(card => new ZoneMove(card, ZoneType.Graveyard))]);
    }

    private static Permanent Copy(TestGame game, Permanent original, Player by)
    {
        using var scope = game.Game.EnterScope();
        return TokenFactory.CreateCopies(original, by, 1, game.Services.Zones).Single();
    }

    /// <summary>The cases: each leaves the live game with its firings waiting, and says how many cards each seat draws.</summary>
    private static readonly Dictionary<string, Func<TestGame, Task<int[]>>> Cases = new(StringComparer.Ordinal)
    {
        ["own creature dies"] = game =>
        {
            Kill(game, Put(game, game.Alice));
            return Task.FromResult(new[] { 1, 0, 0 });
        },
        ["owned by one, controlled by another"] = game =>
        {
            var card = Put(game, game.Alice);
            Steal(game, card, game.Bob);
            Kill(game, card);
            return Task.FromResult(new[] { 0, 1, 0 });
        },
        ["a token copy under another seat"] = game =>
        {
            var original = Put(game, game.Alice);
            Kill(game, Copy(game, original, game.Bob));
            return Task.FromResult(new[] { 0, 1, 0 });
        },
        ["a generated card by name, taken by another seat"] = game =>
        {
            Kill(game, ControlledNotOwned.Put(game, game.Alice, game.Bob, "Purple-Crystal Crab"));
            return Task.FromResult(new[] { 0, 1, 0 });
        },
        ["a third seat's token"] = game =>
        {
            var original = Put(game, game.Alice);
            Kill(game, Copy(game, original, game.Carol));
            return Task.FromResult(new[] { 0, 0, 1 });
        },
        ["four die together"] = game =>
        {
            var (a1, a2, third, c) = (Put(game, game.Alice), Put(game, game.Alice), Put(game, game.Alice), Put(game, game.Carol));
            Steal(game, third, game.Bob);
            Kill(game, a1, a2, third, c);
            return Task.FromResult(new[] { 2, 1, 1 });
        },
        ["an original and its token copy die together"] = game =>
        {
            var original = Put(game, game.Alice);
            Kill(game, original, Copy(game, original, game.Bob));
            return Task.FromResult(new[] { 1, 1, 0 });
        },
        ["exiled instead of dying"] = game =>
        {
            var card = Put(game, game.Alice);
            game.Leave(card, ZoneType.Exile);
            return Task.FromResult(new[] { 0, 0, 0 });
        },
        ["Rest in Peace replaces the death"] = async game =>
        {
            await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
            Kill(game, Put(game, game.Alice));
            return [0, 0, 0];
        },
        ["back on the battlefield before it resolves"] = game =>
        {
            var card = Put(game, game.Alice);
            Kill(game, card);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
            return Task.FromResult(new[] { 1, 0, 0 });
        },
        ["back, and dying again before the first resolves"] = game =>
        {
            var card = Put(game, game.Alice);
            Kill(game, card);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
            Kill(game, card);
            return Task.FromResult(new[] { 2, 0, 0 });
        },
    };

    public static TheoryData<string, bool, bool> Matrix()
    {
        var data = new TheoryData<string, bool, bool>();
        foreach (var name in Cases.Keys)
        foreach (var stacked in new[] { false, true })
        foreach (var supplied in new[] { false, true })
            data.Add(name, stacked, supplied);
        return data;
    }

    private static TestGame Table3() => Table.New(Variant.ThreeSeats, ScenarioKit.Library);

    private static void PutOnTheStack(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
    }

    private static SandboxGame Fork(IReadOnlyList<Player> players, Majik.Core.Stack.Stack stack, TurnState? turn, bool supplied) =>
        SandboxGame.From(players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: supplied ? stack : null, liveTurnState: turn, cardRepo: EmbeddedCardRepository.Shared);

    private static SandboxGame Fork(TestGame game, bool supplied) =>
        Fork(game.Players, game.Services.Stack, game.Services.TurnState, supplied);

    private static void CheckFirings(SandboxGame fork, bool stacked, int count)
    {
        fork.State.StackCopyIssues.Should().BeEmpty();
        fork.Game.Services.Triggers.PendingCount.Should().Be(stacked ? 0 : count);
        fork.Game.Services.Stack.Count.Should().Be(stacked ? count : 0);
    }

    private static IEnumerable<string[]> Hands(IEnumerable<Player> seats) =>
        seats.Select(p => p.Zones.Hand.GetCards().Select(c => c.Name).ToArray());

    private static string[][] Drawn(int[] draws) => [.. draws.Select(n => ScenarioKit.Library.Take(n).ToArray())];

    private static async Task Settle(SandboxGame fork)
    {
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task ACopyOfTheGame_CarriesEachFiring_ForTheControllerItHadWhenTheCreatureDied(string name, bool stacked, bool supplied)
    {
        using var game = Table3();
        var expected = await Cases[name](game);
        if (stacked) PutOnTheStack(game);
        var firings = expected.Sum();
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        var fork = Fork(game, supplied);
        var again = Fork(fork.State.Players, fork.Game.Services.Stack, fork.State.TurnState, supplied);
        foreach (var copy in new[] { fork, again }) CheckFirings(copy, stacked, firings);

        await Settle(fork);
        await Settle(again);
        Hands(fork.State.Players).Should().BeEquivalentTo(Drawn(expected), o => o.WithStrictOrdering());
        Hands(again.State.Players).Should().BeEquivalentTo(Drawn(expected), o => o.WithStrictOrdering());
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount)
            .Should().Be(before, "the copies share nothing with the live game");

        await game.ResolveAsync();
        Hands(game.Players).Should().BeEquivalentTo(Drawn(expected), o => o.WithStrictOrdering(), "the live game draws the same");
    }

    // CR 603.3a, 603.10a. Exercise the actual registration of every claimed card, including factories.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EveryClaimedCardByName_CarriesItsOwnDrawIntoTheFork(bool stacked, bool supplied)
    {
        var proof = new DiesDrawProof();
        var names = proof.CardsIn(DiesDrawProofTests.One).Concat(proof.CardsIn(DiesDrawProofTests.More)).ToList();
        names.Should().Contain(["Spore Crawler", "Youthful Scholar", "Filigree Familiar"]);
        foreach (var name in names)
        {
            using var game = Table3();
            OtherLines.DeclineUnscriptedEntrySearch(game);
            var card = ControlledNotOwned.Put(game, game.Alice, game.Bob, name);
            await game.ResolveAsync(); // Settle any entry trigger first.
            Kill(game, card);
            if (stacked) PutOnTheStack(game);
            var fork = Fork(game, supplied);
            CheckFirings(fork, stacked, 1);
            await Settle(fork);
            var count = DiesDrawProof.Cards(DiesDrawProofTests.Family.LinesOf(name).Single().Reading);
            Hands(fork.State.Players).Should().BeEquivalentTo(Drawn([0, count, 0]), o => o.WithStrictOrdering(), name);
            Hands(game.Players).Should().OnlyContain(hand => hand.Length == 0, name);
        }
    }

    /// <summary>CR 101.4, 603.3b: each controller orders their own; the copy stacks them as the live game does.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheStackOfACopy_IsInTheOrderOfTheLiveOne(bool supplied)
    {
        using var game = Table3();
        var (a1, a2, third, c) = (Put(game, game.Alice), Put(game, game.Alice), Put(game, game.Alice), Put(game, game.Carol));
        Steal(game, third, game.Bob);
        Kill(game, a1, a2, third, c);
        PutOnTheStack(game);

        var fork = Fork(game, supplied);
        (string Source, string Controller)[] Order(IEnumerable<ITriggeredAbility> stack, Func<Player, string> name) =>
            [.. stack.Select(t => (((ICard)t.Source!).InstanceId.ToString(), name(t.Controller)))];
        var live = Order(game.Services.Stack.GetAll().OfType<ITriggeredAbility>(), p => p.Name);
        live.Should().HaveCount(4);
        Order(fork.Game.Services.Stack.GetAll().OfType<ITriggeredAbility>(), p => p.Name).Should().Equal(live);
    }

    /// <summary>CR 800.4a: a player who leaves takes their firing with them; the others stay.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task APlayerWhoConcedesInACopy_TakesOnlyTheirFiring(bool stacked, bool supplied)
    {
        using var game = Table3();
        var (a, b, c) = (Put(game, game.Alice), Put(game, game.Bob), Put(game, game.Carol));
        Kill(game, a, b, c);
        if (stacked) PutOnTheStack(game);

        var fork = Fork(game, supplied);
        var concession = fork.Game.ConcedeWhenNextChecked(fork.State.PlayerFor(game.Bob));
        await Settle(fork);
        await concession.WaitAsync(HangGuard.Bound);
        fork.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(fork.State.PlayerFor(game.Bob));
        Hands(fork.State.Players.Where(p => p.Name != game.Bob.Name)).Should().BeEquivalentTo(Drawn([1, 1]),
            o => o.WithStrictOrdering(), "the two seats that stayed draw");

        await game.ResolveAsync();
        Hands(game.Players).Should().BeEquivalentTo(Drawn([1, 1, 1]), o => o.WithStrictOrdering(), "the live game keeps all three");
    }

    /// <summary>CR 113.7a, 603.3b, 800.4a (#6504): the sources' owner leaves while the firings of two survivors and their own
    /// wait. The survivors' firings stay, in the same order, whether the owner left the live game before it was copied or
    /// leaves in the copy; the sources are then in no zone of either.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheOwnerOfTheSourcesLeaves_AndTheSurvivorsFiringsAreTheSameInACopy(bool leftBeforeTheCopy, bool supplied)
    {
        using var game = Table3();
        var (forCarol, forAlice, own) = (Put(game, game.Bob), Put(game, game.Bob), Put(game, game.Bob));
        Steal(game, forCarol, game.Carol);
        Steal(game, forAlice, game.Alice);
        Kill(game, forCarol, forAlice, own);
        if (leftBeforeTheCopy) game.Game.Leave(game.Bob, LeaveReason.Conceded);

        var fork = Fork(game, supplied);
        var again = Fork(fork.State.Players, fork.Game.Services.Stack, fork.State.TurnState, supplied);
        if (!leftBeforeTheCopy)
        {
            CheckFirings(fork, stacked: false, 3);
            foreach (var copy in new[] { fork, again }) copy.Game.Leave(copy.State.Players[1], LeaveReason.Conceded);
            game.Game.Leave(game.Bob, LeaveReason.Conceded);
        }
        foreach (var copy in new[] { fork, again }) CheckFirings(copy, stacked: false, 2);

        static string[] StackOrder(Majik.Core.Game.Game played)
        {
            using (played.EnterScope()) played.Services.Triggers.PutPendingTriggersOnStack(played.Players[0]);
            var stacked = played.Services.Stack.GetAll().OfType<ITriggeredAbility>().ToList();
            stacked.Should().OnlyContain(t => ((Card)t.Source!).HasLeftTheGame);
            return [.. stacked.Select(t => $"{((ICard)t.Source!).InstanceId} {t.Controller.Name}")];
        }

        var live = StackOrder(game.Game);
        live.Should().BeEquivalentTo([$"{forCarol.InstanceId} {game.Carol.Name}", $"{forAlice.InstanceId} {game.Alice.Name}"]);
        StackOrder(fork.Game).Should().Equal(live);
        StackOrder(again.Game).Should().Equal(live);

        await Settle(fork);
        await Settle(again);
        await game.ResolveAsync();
        foreach (var seats in new[] { fork.State.Players, again.State.Players, game.Players })
            Hands(seats.Where(p => p.Name != game.Bob.Name)).Should().BeEquivalentTo(Drawn([1, 1]), o => o.WithStrictOrdering());
    }

    /// <summary>CR 400.7, 603.3a: in one copy the creature comes back under its owner and dies again; the firing it left
    /// behind is still its former controller's, and the second death is its owner's.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ACreatureReturnedInOneCopyOnly_LeavesTheLiveFiringAlone(bool stacked, bool supplied)
    {
        using var game = Table3();
        var card = Put(game, game.Alice);
        Steal(game, card, game.Bob);
        Kill(game, card);
        if (stacked) PutOnTheStack(game);

        var fork = Fork(game, supplied);
        var other = Fork(game, supplied);
        var copy = (Permanent)fork.State.CardMap[card.InstanceId];
        using (fork.Game.EnterScope()) fork.Game.Services.Zones.MoveCard(copy, ZoneType.Graveyard, ZoneType.Battlefield, fork.State.PlayerFor(game.Alice));
        using (fork.Game.EnterScope())
            fork.Game.Services.Zones.MoveCardsTo([new ZoneMove(copy, ZoneType.Graveyard)]);
        await Settle(fork);
        await Settle(other);

        Hands(fork.State.Players).Should().BeEquivalentTo(Drawn([1, 1, 0]), o => o.WithStrictOrdering(), "it died again under its owner");
        Hands(other.State.Players).Should().BeEquivalentTo(Drawn([0, 1, 0]), o => o.WithStrictOrdering(), "the other copy never saw it return");
        await game.ResolveAsync();
        Hands(game.Players).Should().BeEquivalentTo(Drawn([0, 1, 0]), o => o.WithStrictOrdering());
    }
}
