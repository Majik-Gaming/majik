using Majik.Core.CardData;

namespace Majik.Core.CardText;

/// <summary>
/// What one call of the definition generator has already read of a card. Every family reads every line, so the card is
/// cut into lines and a line's self-references are marked hundreds of times over; inside <see cref="Enter"/> each is
/// done once. It is this thread's, lasts only as long as the scope, and holds nothing outside one: the game path never
/// opens one. A card is not changed while it is generated.
/// </summary>
internal static class LineReadingCache
{
    [ThreadStatic] private static Scope? _current;

    internal static Scope? Current => _current;

    internal static Scope Enter() => _current = new Scope(_current);

    internal sealed class Scope(Scope? outer) : IDisposable
    {
        internal Dictionary<CardEntity, PrintedLines.Source> Lines { get; } = [];
        internal Dictionary<(CardEntity Card, string Line), string> Marked { get; } = [];

        public void Dispose() => _current = outer;
    }
}
