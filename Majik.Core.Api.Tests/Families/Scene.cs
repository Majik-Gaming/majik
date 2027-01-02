using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What one seat holds at a moment: the figures a node's <c>Check</c> compares.</summary>
public sealed record SeatState(int Life, IReadOnlyList<string> Hand, int Library, IReadOnlyList<string> Graveyard,
    IReadOnlyList<string> Battlefield, int Exile);

/// <summary>Every seat's state, in seat order: the <c>Before</c> and <c>After</c> of a proof (4.2).</summary>
public sealed record Snapshot(IReadOnlyList<SeatState> Seats)
{
    public SeatState this[int seat] => Seats[seat];

    /// <summary>What each seat of the game holds now, in turn order from the first seat.</summary>
    public static Snapshot Of(TestGame game) => new([.. game.Players.Select(p => new SeatState(
        p.LifeTotal,
        [.. p.Zones.Hand.GetCards().Select(c => c.Name)],
        p.Zones.Library.GetCards().Count(),
        [.. p.Zones.Graveyard.GetCards().Select(c => c.Name)],
        [.. p.Zones.Battlefield.GetCards().Select(c => c.Name)],
        p.Zones.Exile.GetCards().Count()))]);
}

/// <summary>
/// The scene a node's proof arranges and plays in (line-shape proof design 4.2): a real game
/// with distinct cards in each library, the seat of "you" and what the arrangement noted for
/// the check. Create it in a synchronous method that then plays it.
/// </summary>
public sealed class Scene : IDisposable
{
    private readonly Player? _you;

    internal Scene(Variant variant)
    {
        Game = Table.New(variant);
        _you = Table.Of(Game).You;
    }

    public Scene(int seats = 2)
    {
        Game = new TestGame(
            new TestSeat(Deck: ScenarioKit.Library),
            new TestSeat(Deck: ScenarioKit.Library),
            seats > 2 ? new TestSeat(Deck: ScenarioKit.Library) : null);
    }

    /// <summary>A scene of a Commander game: the commanders of each seat, in seat order (CR 903.3). A seat given
    /// null, or past the list, has none.</summary>
    public Scene(string[]?[] commanders)
    {
        TestSeat Seat(int number) => new(Deck: ScenarioKit.Library, Commanders: commanders.Length > number ? commanders[number] : null);
        Game = new TestGame(Seat(0), Seat(1), commanders.Length > 2 ? Seat(2) : null,
            format: Majik.Core.Rules.GameFormat.Commander);
    }

    public TestGame Game { get; }

    /// <summary>"You" of the node: the first seat.</summary>
    public Player You => _you ?? Game.Alice;

    /// <summary>What the arrangement made the check need (the near miss, the object chosen).</summary>
    public Dictionary<string, object?> Facts { get; } = [];

    public Snapshot Snapshot() => Families.Snapshot.Of(Game);

    public void Dispose() => Game.Dispose();
}
