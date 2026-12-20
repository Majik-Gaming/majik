using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Zones;

/// <summary>CR 601.2a — a synchronous rules probe reads the library without the proposed spell.
/// The projection changes no zone or card and does not follow asynchronous work.</summary>
internal sealed class LibraryReadProjection : IDisposable
{
    private readonly ThreadLocal<IReadOnlyList<ICard>?> _view;
    private readonly IReadOnlyList<ICard>? _previous;
    private readonly ContinuousEffectsService.ReadCaches? _caches;

    internal LibraryReadProjection(ThreadLocal<IReadOnlyList<ICard>?> view, IReadOnlyList<ICard>? cards,
        ContinuousEffectsService? effects)
    {
        _view = view;
        _previous = view.Value;
        _caches = effects?.IsolateReadCaches();
        view.Value = cards;
    }

    public void Dispose()
    {
        _view.Value = _previous;
        _caches?.Dispose();
    }

    /// <summary>Standing visibility and snapshots read the actual libraries (CR 401.2–5).</summary>
    internal static IDisposable? ReadActual(Player player) => player.Game is { } game
        ? ReadActual(game.Players)
        : (player.Zones.Library as Zone)?.ReadActual();

    internal static IDisposable? ReadActual(IReadOnlyList<Player> players)
    {
        ActualReads? actual = null;
        for (var index = 0; index < players.Count; index++)
            if (players[index].Zones.Library is Zone library && library.ReadActual() is { } restored)
                (actual ??= new()).Views.Add(restored);
        return actual;
    }

    private sealed class ActualReads : IDisposable
    {
        internal List<LibraryReadProjection> Views { get; } = [];

        public void Dispose()
        {
            for (var index = Views.Count - 1; index >= 0; index--) Views[index].Dispose();
        }
    }
}
