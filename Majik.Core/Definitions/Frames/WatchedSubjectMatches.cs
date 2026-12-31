using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>Identical subject filters share characteristic reads within one event or preview (CR 603.2).</summary>
internal struct WatchedSubjectMatches
{
    private ((ObjectFilter Filter, Player You, Permanent? Source) Key, bool Value)? _first;
    private Dictionary<(ObjectFilter Filter, Player You, Permanent? Source), bool>? _more;

    internal bool For(WatchedSubject subject, Permanent subjectCard, Permanent? source, Player you,
        bool atDeclaration = false)
    {
        var key = (subject.What, you, LiveDefinition.ReadsNoSource(subject.What) ? null : source);
        if (_first is { } first && first.Key == key) return first.Value;
        if (_more?.TryGetValue(key, out var cached) == true) return cached;
        var matches = subject.MatchesFilter(subjectCard, source, you, atDeclaration);
        if (_first is null) _first = (key, matches);
        else (_more ??= []).Add(key, matches);
        return matches;
    }
}
