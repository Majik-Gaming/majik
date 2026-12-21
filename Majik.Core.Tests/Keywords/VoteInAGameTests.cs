using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using Effect = Majik.Core.Abilities.Effect;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.Keywords;

/// <summary>
/// CR 701.38a-d, 101.4b, 608.2c, 707.10, 800.4a and 800.4i: the public vote, proved in real games through a spell on the stack.
/// The cards that vote are built on it in later slices.
/// </summary>
public sealed class VoteInAGameTests
{
    private const string Wild = "wild";
    private const string Free = "free";

    /// <summary>Notes how many votes <paramref name="Option"/> had as this instruction resolved.</summary>
    private sealed record Tally(string Option, List<string> Log) : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            Log.Add($"{Option}:{new QuantityDef.VotesFor(Option).Evaluate(context)}");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Table : IDisposable
    {
        public Table(int seats, Player? active = null)
        {
            Game = new TestGame(
                carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null, erin: seats > 4 ? new() : null);
            Game.SetTurn(active ?? Game.Alice);
            Game.Services.Decisions.Decided += entry =>
            {
                if (entry.Decision is DeclarativeChoice { Request.Vote: not null } vote)
                    Asked.Add((vote.For.Name, vote.Context.Prompt));
            };
        }

        public TestGame Game { get; }
        public List<(string Voter, string Prompt)> Asked { get; } = [];
        public List<string> Log { get; } = [];

        public EffectDef.Vote Vote() => new(Seq.Of(Wild, Free),
            new EffectDef.Sequence(Seq.Of<EffectDef>(new Tally(Wild, Log), new Tally(Free, Log))));

        /// <summary>A vote spell of <paramref name="caster"/>'s on the stack.</summary>
        public Spell Push(Player caster, EffectDef? effect = null)
        {
            var card = new Majik.Core.Cards.Spell("Ballot fixture", "{0}");
            card.SetOwner(caster);
            var resolved = effect ?? Vote();
            return Game.PushSpell(caster, card,
                new Effect("vote", rc => resolved.Resolve(new EffectContext(rc, card))));
        }

        /// <summary><paramref name="player"/> votes for <paramref name="option"/> the next time they are asked.</summary>
        public void Says(Player player, string option, Action? meanwhile = null) =>
            Game.Script(player).QueueChoice(_ =>
            {
                meanwhile?.Invoke();
                return [option];
            });

        /// <summary>Who has a ballot question answered, in the order asked.</summary>
        public IEnumerable<string> Voters => Asked.Select(asked => asked.Voter);

        public void Concede(Player player) => _ = Game.Game.ConcedeWhenNextChecked(player);

        public void Dispose() => Game.Dispose();
    }

    private static Player[] Seats(Table table) => [.. table.Game.Players];

    [Fact]
    public async Task VotingGoesInTurnOrderFromTheControllerNotTheActivePlayer()
    {
        using var table = new Table(3);
        var (alice, bob, carol) = (table.Game.Alice, table.Game.Bob, table.Game.Carol);
        table.Says(alice, Wild);
        table.Says(bob, Wild);
        table.Says(carol, Wild);
        table.Push(bob);

        await table.Game.ResolveAsync();

        table.Voters.Should().Equal("Bob", "Carol", "Alice");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task EveryPlayerVotesOnceStartingWithTheController(int seats)
    {
        using var table = new Table(seats);
        var players = Seats(table);
        foreach (var player in players) table.Says(player, Wild);
        table.Push(players[1]);

        await table.Game.ResolveAsync();

        table.Voters.Should().Equal(players.Skip(1).Append(players[0]).Select(p => p.Name));
        table.Log.Should().Equal($"wild:{seats}", "free:0");
    }

    [Fact]
    public async Task EachVoterIsToldTheEarlierBallotsAndNoLaterOne()
    {
        using var table = new Table(3);
        var (alice, bob, carol) = (table.Game.Alice, table.Game.Bob, table.Game.Carol);
        table.Says(alice, Wild);
        table.Says(bob, Free);
        table.Says(carol, Wild);
        table.Push(alice);

        await table.Game.ResolveAsync();

        table.Asked.Select(asked => asked.Prompt).Should().Equal(
            "Vote for wild or free. No votes yet.",
            "Vote for wild or free. Votes so far: Alice voted wild.",
            "Vote for wild or free. Votes so far: Alice voted wild, Bob voted free.");
    }

    [Theory]
    [InlineData(Wild, Free, Wild, "wild:2", "free:1")]
    [InlineData(Free, Free, Free, "wild:0", "free:3")]
    public async Task OutcomesReadTheirOwnCountAndResolveInPrintedOrder(
        string first, string second, string third, string wild, string free)
    {
        using var table = new Table(3);
        table.Says(table.Game.Alice, first);
        table.Says(table.Game.Bob, second);
        table.Says(table.Game.Carol, third);
        table.Push(table.Game.Alice);

        await table.Game.ResolveAsync();

        table.Log.Should().Equal(wild, free);
    }

    [Fact]
    public async Task APlayerWhoLeavesBeforeTheirVoteIsNotAskedAndNobodyVotesForThem()
    {
        using var table = new Table(3);
        var (alice, bob, carol) = (table.Game.Alice, table.Game.Bob, table.Game.Carol);
        table.Says(alice, Wild, () => table.Concede(carol));
        table.Says(alice, Wild);
        table.Says(bob, Free);
        table.Push(alice);

        await table.Game.ResolveAsync();

        carol.HasLost.Should().BeTrue();
        table.Voters.Should().Equal("Alice", "Bob");
        table.Log.Should().Equal("wild:1", "free:1");
    }

    [Fact]
    public async Task APlayerWhoLeavesAtTheirOwnPromptCastsNoVote()
    {
        using var table = new Table(3);
        var (alice, bob, carol) = (table.Game.Alice, table.Game.Bob, table.Game.Carol);
        table.Says(alice, Wild);
        table.Says(bob, Wild, () => table.Concede(bob));
        table.Says(carol, Free);
        table.Push(alice);

        await table.Game.ResolveAsync();

        bob.HasLost.Should().BeTrue();
        table.Log.Should().Equal("wild:1", "free:1");
    }

    [Fact]
    public async Task ABallotStaysCountedAfterItsVoterLeaves()
    {
        using var table = new Table(3);
        var (alice, bob, carol) = (table.Game.Alice, table.Game.Bob, table.Game.Carol);
        table.Says(alice, Free);
        table.Says(bob, Wild);
        table.Says(carol, Free, () => table.Concede(bob));
        table.Says(carol, Free);
        table.Push(alice);

        await table.Game.ResolveAsync();

        bob.HasLost.Should().BeTrue();
        table.Log.Should().Equal("wild:1", "free:2");
    }

    [Fact]
    public async Task NothingIsDoneForAControllerWhoLeavesDuringTheVote()
    {
        using var table = new Table(3);
        var (alice, bob, carol) = (table.Game.Alice, table.Game.Bob, table.Game.Carol);
        table.Says(alice, Wild);
        table.Says(bob, Wild, () => table.Concede(alice));
        table.Says(bob, Wild);
        table.Says(carol, Wild);
        table.Push(alice);

        await table.Game.ResolveAsync();

        alice.HasLost.Should().BeTrue();
        table.Log.Should().BeEmpty();
        table.Game.Players.Count(p => !p.HasLost).Should().Be(2);
    }

    [Fact]
    public async Task ACopyOfTheSpellHoldsItsOwnVote()
    {
        using var table = new Table(2);
        var (alice, bob) = (table.Game.Alice, table.Game.Bob);
        var spell = table.Push(alice);
        using (table.Game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(table.Game.Services.Stack, spell);
        table.Says(alice, Wild);
        table.Says(bob, Wild);
        table.Says(alice, Free);
        table.Says(bob, Free);

        await table.Game.ResolveAsync();

        table.Log.Should().Equal("wild:2", "free:0", "wild:0", "free:2");
    }

    [Theory]
    [InlineData("banana")]
    [InlineData(null)]
    public async Task AnAnswerThatIsNoOptionOrIsEmptyIsRefused(string? answer)
    {
        using var table = new Table(2);
        var refused = new List<RefusedAnswer>();
        table.Game.Services.Decisions.Refused += refused.Add;
        table.Game.Script(table.Game.Alice).QueueChoice(_ => answer is null ? [] : [answer]);
        table.Says(table.Game.Bob, Free);
        table.Push(table.Game.Alice);
        using var faults = Majik.Core.Game.EngineDiagnostics.Collect();

        await table.Game.ResolveAsync();

        refused.Should().ContainSingle();
        faults.Faults.Should().ContainSingle();
    }

    [Fact]
    public async Task AVoteCountOutsideAVoteOrOfAnUnofferedOptionThrows()
    {
        using var table = new Table(2);
        var bare = new EffectContext(
            new ResolutionContext(table.Game.Alice, null, table.Game.Context(), []), null);
        var voted = bare.WithVotes(new VoteTally([Wild, Free], []));

        FluentActions.Invoking(() => new QuantityDef.VotesFor(Wild).Evaluate(bare))
            .Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => new QuantityDef.VotesFor("banana").Evaluate(voted))
            .Should().Throw<InvalidOperationException>();
        new QuantityDef.VotesFor(Wild).Evaluate(voted).Should().Be(0);
        await Task.CompletedTask;
    }

    [Fact]
    public void EveryCopyOfAContextKeepsTheTally()
    {
        using var table = new Table(2);
        var tally = new VoteTally([Wild, Free], [new Ballot(table.Game.Bob, Free)]);
        var context = new EffectContext(
            new ResolutionContext(table.Game.Alice, null, table.Game.Context(), []), null).WithVotes(tally);

        new[]
        {
            context.WithX(3),
            context.WithDiscoveredManaValue(2),
            context.ForTargetlessPlayer(table.Game.Bob),
            context.ForMode(0, 0, 0),
        }.Should().OnlyContain(copy => ReferenceEquals(copy.Votes, tally));
        context.WithVotes(tally).WithDiscoveredManaValue(5).DiscoveredManaValue.Should().Be(5);
    }

    [Theory]
    [InlineData(true, Wild)]
    [InlineData(false, Free)]
    public async Task TheSharedBotPolicyBacksItsOwnVoteAndOpposesAnOpponents(bool controls, string expected)
    {
        using var table = new Table(2);
        var (alice, bob) = (table.Game.Alice, table.Game.Bob);
        var caster = controls ? bob : alice;
        if (caster == alice) table.Says(alice, Wild);
        table.Game.SetAgent(bob, new HeuristicBotAgent());
        if (caster == bob) table.Says(alice, Wild);
        table.Push(caster);

        await table.Game.ResolveAsync();

        table.Log.Should().Equal(expected == Wild ? ["wild:2", "free:0"] : ["wild:1", "free:1"]);
    }
}
