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
}
