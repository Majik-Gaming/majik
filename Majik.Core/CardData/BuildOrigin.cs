using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;

namespace Majik.Core.CardData;

/// <summary>
/// #6099 — while a card is built, what it registers on the game's replacement bus and event bus is the
/// card's: how it enters (CR 614.1c–d, 614.12: "enters tapped", "enters with counters"), what it does from
/// a zone it is not in (CR 702.52a: dredge from the graveyard) and the subscriptions it keeps. A copy of the
/// game for one seat must leave out what a card hidden from that seat registered (CR 400.2), so every
/// registration says whose it is. It is recorded here, once for every build path, never by a factory:
/// <c>using var origin = BuildOrigin.Begin(…)</c> before the build, <see cref="Stamp"/> with the finished
/// card, and the end of the <c>using</c> closes the recording whether the build finished or threw. Builds
/// nest (a token or a template built during a build): the inner one claims its own registrations first, and
/// the outer one what is left.
/// </summary>
internal sealed class BuildOrigin : IDisposable
{
    private readonly ReplacementBus? _replacements;
    private readonly EventBus? _events;
    private readonly int _firstReplacement;
    private readonly int _mark;
    private bool _open;

    private BuildOrigin(ReplacementBus? replacements, EventBus? events, int firstReplacement)
    {
        _replacements = replacements;
        _events = events;
        _firstReplacement = firstReplacement;
        _mark = events?.BeginBuild() ?? 0;
        _open = events is not null;
    }

    /// <param name="firstReplacement">The index in the bus of the first replacement the build registers; the
    /// bus's count now when null.</param>
    internal static BuildOrigin Begin(ReplacementBus? replacements, IEventBus? events, int? firstReplacement = null) =>
        new(replacements, events as EventBus, firstReplacement ?? replacements?.Count ?? 0);

    /// <summary>The build is finished: everything it registered is <paramref name="built"/>'s.</summary>
    internal void Stamp(ICard? built)
    {
        if (built is not Card card) return;
        _replacements?.StampBuild(_firstReplacement, card);
        Close(card);
    }

    public void Dispose() => Close(null);

    private void Close(Card? card)
    {
        if (!_open) return;
        _open = false;
        _events!.EndBuild(_mark, card);
    }
}
