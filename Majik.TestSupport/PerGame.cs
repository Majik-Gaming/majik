using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Majik.TestSupport;

/// <summary>What a fixture remembers about a game, for as long as that game is alive. One fixture object plays every row
/// of a theory, so a dictionary by game would hold each finished game, its board and its library, until the run ends
/// (project item 362469204: 14 GB after 100,000 rows).</summary>
public sealed class PerGame<T>
{
    private readonly ConditionalWeakTable<TestGame, StrongBox<T>> _held = [];

    public T this[TestGame game]
    {
        get => TryGetValue(game, out var value) ? value
            : throw new KeyNotFoundException("The fixture remembers nothing about this game.");
        set => _held.AddOrUpdate(game, new StrongBox<T>(value));
    }

    public bool TryGetValue(TestGame game, [MaybeNullWhen(false)] out T value)
    {
        var found = _held.TryGetValue(game, out var box);
        value = found ? box!.Value! : default;
        return found;
    }

    public T? GetValueOrDefault(TestGame game) => TryGetValue(game, out var value) ? value : default;

    public T GetValueOrDefault(TestGame game, T otherwise) => TryGetValue(game, out var value) ? value : otherwise;

    public bool Remove(TestGame game, [MaybeNullWhen(false)] out T value) =>
        TryGetValue(game, out value) && _held.Remove(game);
}
