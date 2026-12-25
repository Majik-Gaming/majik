using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"X. If [condition], Y instead." in a resolving ability (project 352984886, slice 3): one of two instructions,
/// chosen once as the ability resolves (CR 608.2c, 608.2h). It is no intervening "if" (CR 603.4) and no replacement
/// (CR 614).</summary>
public sealed class InsteadIfInAGameTests
{
    private const string Head = "Whenever a land you control enters";

    private const string Swarm = "create a 1/1 green Insect creature token. If you control six or more lands, "
        + "create a token that's a copy of this creature instead";

    private static TestGame Seats(int seats) =>
        seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static Permanent Source(TestGame game, Player you) => (Permanent)game.Place(you,
        (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Swarm", "", 1, 1)
            .WithAbility(TriggerProductGame.Frame(Head, Swarm)).Build(), you), ZoneType.Battlefield);

    private static Permanent[] Tokens(Player seat) =>
        [.. seat.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken)];

    private static int Copies(Player seat) => Tokens(seat).Count(token => token.Name == "Fixture Swarm");

    private static int Insects(Player seat) => Tokens(seat).Count(token => token.Name == "Insect Token");

    private static void Lands(TestGame game, Player you, int count)
    {
        for (var i = 0; i < count; i++) game.Place(you, "Forest");
    }

    // CR 608.2c, 608.2h: the sixth land is itself the trigger's; five make an Insect, six and more a copy.
    [Theory]
    [InlineData(2, 4, 1, 0)]
    [InlineData(4, 4, 1, 0)]
    [InlineData(2, 5, 0, 1)]
    [InlineData(4, 5, 0, 1)]
    [InlineData(2, 6, 0, 1)]
    [InlineData(4, 8, 0, 1)]
    public async Task The_land_count_is_judged_as_it_resolves(int seats, int before, int insects, int copies)
    {
        using var game = Seats(seats);
        Source(game, game.Alice);
        Lands(game, game.Alice, before);

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();

        Assert.Equal((insects, copies), (Insects(game.Alice), Copies(game.Alice)));
        foreach (var other in game.Players.Skip(1)) Assert.Empty(Tokens(other));
    }

    // CR 603.4 does not apply: the count is not asked as it triggers. A sixth land after the trigger gives a copy.
    [Fact]
    public async Task A_land_that_arrives_before_it_resolves_counts()
    {
        using var game = new TestGame();
        Source(game, game.Alice);
        Lands(game, game.Alice, 4);

        game.Enter(game.Alice, "Forest");
        game.Place(game.Alice, "Forest");
        await game.ResolveAsync();

        Assert.Equal((0, 1), (Insects(game.Alice), Copies(game.Alice)));
    }

    // CR 608.2h: a land lost before it resolves gives an Insect.
    [Fact]
    public async Task A_land_that_left_before_it_resolves_does_not_count()
    {
        using var game = new TestGame();
        Source(game, game.Alice);
        var lost = (Card)game.Place(game.Alice, "Forest");
        Lands(game, game.Alice, 4);

        game.Enter(game.Alice, "Forest");
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(lost, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal((1, 0), (Insects(game.Alice), Copies(game.Alice)));
    }

    // CR 608.2h, 111.12: with the source gone, a copy of how it last was.
    [Theory]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    public async Task A_departed_source_is_copied_as_it_last_was(ZoneType to)
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice);
        Lands(game, game.Alice, 5);

        game.Enter(game.Alice, "Forest");
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Battlefield, to);
        await game.ResolveAsync();

        Assert.Equal((0, 1), (Insects(game.Alice), Copies(game.Alice)));
    }

    // CR 603.2c, 707.2: two lands together are two triggers for each swarm; the tokens have the ability and trigger for
    // the next land, not for the one that made them.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Copies_copy_on_the_next_land(int seats)
    {
        using var game = Seats(seats);
        Source(game, game.Alice);
        Source(game, game.Alice);
        Lands(game, game.Alice, 5);

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Equal((0, 2), (Insects(game.Alice), Copies(game.Alice)));

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Equal((0, 6), (Insects(game.Alice), Copies(game.Alice)));
    }

    // Growth: four swarm lands with six lands double the swarm each time, and each trigger makes one token.
    [Fact]
    public async Task The_swarm_doubles_each_turn_and_stays_fast()
    {
        using var game = new TestGame();
        Source(game, game.Alice);
        Lands(game, game.Alice, 5);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var bytes = GC.GetTotalAllocatedBytes();

        for (var turn = 0; turn < 7; turn++)
        {
            game.Enter(game.Alice, "Forest");
            await game.ResolveAsync();
        }

        Console.WriteLine($"127 landfall resolutions: {clock.ElapsedMilliseconds} ms, "
            + $"{(GC.GetTotalAllocatedBytes() - bytes) / 1_000_000} MB");
        Assert.Equal(127, Copies(game.Alice));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"{clock.ElapsedMilliseconds} ms");
    }

    // Plan section 6: a hundred Swarms and one land, a hundred resolutions on a growing board.
    [Fact]
    public async Task A_hundred_swarms_and_one_land_stay_fast()
    {
        using var game = new TestGame();
        for (var i = 0; i < 100; i++) game.Place(game.Alice, "Scute Swarm");
        Lands(game, game.Alice, 5);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var bytes = GC.GetTotalAllocatedBytes();

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();

        Console.WriteLine($"100 swarms, one land: {clock.ElapsedMilliseconds} ms, {(GC.GetTotalAllocatedBytes() - bytes) / 1_000_000} MB");
        Assert.Equal(100, Tokens(game.Alice).Count(token => token.Name == "Scute Swarm"));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"{clock.ElapsedMilliseconds} ms");
    }

    // The printed cards (CR 608.2c, 608.2h, 701.8a): under the count and at it, at two and four seats.
    [Theory]
    [InlineData(2, 4, 1)]
    [InlineData(4, 4, 1)]
    [InlineData(2, 5, 0)]
    [InlineData(4, 5, 0)]
    public async Task Scute_Swarm_itself_makes_an_Insect_or_a_copy(int seats, int before, int insects)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Scute Swarm");
        Lands(game, game.Alice, before);

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();

        Assert.Equal(insects, Insects(game.Alice));
        Assert.Equal(1 - insects, Tokens(game.Alice).Count(token => token.Name == "Scute Swarm"));
    }

    // CR 608.2c, 702.12b: with three creatures it gets +1/+1; with four +2/+2 and indestructible, never both.
    [Theory]
    [InlineData(2, 2, 3, 2, false)]
    [InlineData(4, 2, 3, 2, false)]
    [InlineData(2, 3, 4, 3, true)]
    [InlineData(4, 3, 4, 3, true)]
    public async Task Slimy_Piper_pumps_by_one_of_the_two(int seats, int others, int power, int toughness, bool indestructible)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 20)]);
        using var game = seats == 2 ? new TestGame(deck, deck) : new TestGame(deck, deck, deck, dave: deck);
        var piper = (Creature)game.Place(game.Alice, "Slimy Piper");
        for (var i = 0; i < others; i++) game.Place(game.Alice, "Grizzly Bears");
        piper.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(new Majik.Core.Players.Agents.CombatPlan(
            [new Majik.Core.Players.Agents.AttackerDeclaration(piper, game.Bob)]));
        var looked = false;
        game.Script(game.Alice).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.DeclareAttackers,
            _ => Majik.Core.Players.Agents.PriorityAction.Pass);
        game.Script(game.Alice).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.DeclareAttackers, _ =>
        {
            looked = true;
            Assert.Equal((power, toughness), (piper.GetEffectivePower(), piper.GetEffectiveToughness()));
            Assert.Equal(indestructible, Majik.Core.Combat.CombatAbilities.HasKeyword(piper, "Indestructible"));
            return Majik.Core.Players.Agents.PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(looked);
        Assert.Equal((2, 1), (piper.GetEffectivePower(), piper.GetEffectiveToughness()));
    }
}
