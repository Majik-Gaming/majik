using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #6382 — a copy of a game takes every seat. What is in force in the game is carried into the copy
/// (#5822), whoever it belongs to, so a copy of some of the seats would carry the omitted players'
/// registrations with those live players and their cards in them: it is refused. A player who has
/// left the game (CR 800.4a) is still one of its seats.
///
/// <para>The other half: a copy of every seat reaches nothing of the game it copies
/// (<see cref="GameGraph"/>, read by reflection, so a new kind of registration or a new link is
/// walked without being listed; a new store is caught by
/// <see cref="StandingRegistrationsGuardTests"/>).</para>
/// </summary>
[Trait("Category", "Guard")]
public sealed class ACopyTakesEverySeatTests(ITestOutputHelper output)
{
    [Fact]
    public void TheGraphSkipsOnlyEmptyImmutableLists()
    {
        using var live = Table();
        var empty = System.Collections.Immutable.ImmutableList<Player>.Empty;
        Assert.False(GameGraph.Of(empty).Paths.ContainsKey(empty));
        var builder = empty.ToBuilder();
        Assert.True(GameGraph.Of(builder).Paths.ContainsKey(builder));
        Assert.True(GameGraph.Of(empty.Add(live.Carol)).Paths.ContainsKey(live.Carol));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfSomeOfTheSeats_IsRefused(bool supplied)
    {
        using var live = Table();
        await ArrangeAsync(live);
        var stack = supplied ? live.Services.Stack : null;

        foreach (var seats in new Player[][]
                 {
                     [live.Alice, live.Bob], [live.Bob, live.Carol], [live.Carol], [live.Alice, live.Alice, live.Bob],
                     [live.Alice, live.Bob, live.Carol.CloneEmpty()],
                     // Every seat and one more: a seat twice, or a player who is none.
                     [live.Alice, live.Bob, live.Carol, live.Alice], [live.Alice, live.Bob, live.Carol, live.Carol.CloneEmpty()],
                 })
        {
            var copying = () => GameBuilder.BuildCopy(seats, stack);
            copying.Should().Throw<ArgumentException>(string.Join(",", seats.Select(p => p.Name)))
                .WithMessage("*every seat*");
        }

        var sandbox = () => SandboxGame.From([live.Alice, live.Bob], new GameRandom(1), _ => new ScriptedAgent(), stack);
        sandbox.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfACopy_TakesEverySeatToo(bool supplied)
    {
        using var live = Table();
        await ArrangeAsync(live);
        var (copy, state) = Copy(live, supplied);

        var copying = () => GameBuilder.BuildCopy([state.PlayerFor(live.Alice), state.PlayerFor(live.Bob)],
            supplied ? copy.Services.Stack : null);
        copying.Should().Throw<ArgumentException>().WithMessage("*every seat*");

        var (child, childState) = GameBuilder.BuildCopy(state.Players, supplied ? copy.Services.Stack : null,
            cards: live.Services.Cards);
        Shared(child, childState, live.Game).Should().BeEmpty();
        NotOfTheParent(Shared(child, childState, copy));
    }

    [Theory] // The guard: every kind of registration in the position, and nothing of the game in its copy.
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfEverySeat_ReachesNothingOfTheGame(bool supplied)
    {
        using var live = Table();
        await ArrangeAsync(live);
        // The position holds what the summary says, or the walk has nothing to find.
        var registered = RegistrationInventory.Of(live.Services);
        foreach (var store in new[] { "effect ", "replacement ", "trigger ", "registry " })
            registered.Should().Contain(line => line.StartsWith(store, StringComparison.Ordinal), store);
        live.Services.Stack.Count.Should().BePositive();
        live.Services.Triggers.PendingCount.Should().BePositive();

        // The order a caller names the seats in is not the omission of one.
        var (copy, state) = GameBuilder.BuildCopy([live.Carol, live.Alice, live.Bob],
            supplied ? live.Services.Stack : null, cards: live.Services.Cards);

        RegistrationInventory.Of(copy.Services).Should().BeEquivalentTo(registered);
        Shared(copy, state, live.Game).Should().BeEmpty();
    }

    [Theory] // CR 800.4a: a player who has left is a seat of the game, not one a caller may leave out.
    [InlineData(false)]
    [InlineData(true)]
    public async Task AfterAPlayerLeaves_TheirSeatIsStillCopied_AndNothingOfTheGameIsReached(bool supplied)
    {
        using var live = Table();
        await ArrangeAsync(live);
        using (live.Game.EnterScope()) live.Game.Leave(live.Carol, LeaveReason.Conceded);
        live.Carol.HasLost.Should().BeTrue();

        var remaining = () => GameBuilder.BuildCopy(live.Game.PlayersInGame,
            supplied ? live.Services.Stack : null);
        remaining.Should().Throw<ArgumentException>().WithMessage("*every seat*");

        var (copy, state) = Copy(live, supplied);
        state.PlayerFor(live.Carol).HasLost.Should().BeTrue();
        Shared(copy, state, live.Game).Should().BeEmpty();

        var (child, childState) = GameBuilder.BuildCopy(state.Players, supplied ? copy.Services.Stack : null,
            cards: live.Services.Cards);
        Shared(child, childState, live.Game).Should().BeEmpty();
        NotOfTheParent(Shared(child, childState, copy));
    }

    // A child inherits what its parent's stack could not carry (#6048): an immutable array of
    // immutable reports, not state of the parent.
    private static void NotOfTheParent(List<string> shared) =>
        shared.Where(line => !line.Contains("Stack.CopyIssues.array", StringComparison.Ordinal))
            .Should().BeEmpty("a child copy is a game of its own too");

    private static TestGame Table() => new(carol: new());

    /// <summary>Carol has a registration in each standing store and a firing waiting.
    /// Alice's spell on the stack targets Carol's creature.</summary>
    private static async Task ArrangeAsync(TestGame live)
    {
        foreach (var player in live.Players)
        {
            live.Place(player, "Mountain", ZoneType.Library);
            live.Place(player, "Grizzly Bears", ZoneType.Library);
        }
        // CR 702.21 — a triggered ability (ward), a continuous effect, a replacement, a casting
        // restriction and an attack tax, all of Carol.
        var terror = (Creature)live.Place(live.Carol, "Tolarian Terror");
        live.Place(live.Carol, "Glorious Anthem");
        live.Place(live.Carol, "Leyline of the Void");
        live.Place(live.Carol, "Drannith Magistrate");
        live.Place(live.Carol, "Ghostly Prison");
        live.Place(live.Carol, "Soul Warden");
        // CR 611.2 — and an effect a resolved spell left behind, on a card of hers.
        live.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(terror, 1, 1));

        var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
        live.AddMana(live.Alice, "R");
        (await live.CastAsync(live.Alice, shock, terror)).Should().BeTrue();
        // Soul Warden sees it: a firing that waits for the next player to get priority (CR 603.3).
        live.Enter(live.Alice, "Grizzly Bears");
    }

    private static (Majik.Core.Game.Game Copy, ClonedGame State) Copy(TestGame live, bool supplied) =>
        GameBuilder.BuildCopy(live.Players, supplied ? live.Services.Stack : null, cards: live.Services.Cards);

    private List<string> Shared(Majik.Core.Game.Game copy, ClonedGame state, Majik.Core.Game.Game of)
    {
        foreach (var player in copy.Players)
            foreach (var card in player.Zones.Library.GetCards()) ((Card)card).MaterializeBehaviour();
        var shared = GameGraph.Of(copy, state.Players, state.Stack, state.TurnState, state.Effects,
            state.CardMap.Values.ToArray()).SharedWith(GameGraph.Of(of));
        foreach (var line in shared.Take(40)) output.WriteLine("SHARED " + line);
        return shared;
    }
}
