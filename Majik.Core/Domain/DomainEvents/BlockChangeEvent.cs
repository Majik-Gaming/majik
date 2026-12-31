using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Kind = Majik.Core.Definitions.TriggerDef.BlockEventKind;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>CR 509.3. One subject of a completed declaration, or one new combat edge. The condition selects the timing.</summary>
internal sealed class BlockChangeEvent(Kind kind, Permanent subject, TriggeringAttack? attack = null,
    Permanent? opposite = null, IReadOnlyList<Permanent>? group = null, bool transition = true, Permanent? added = null) : GameEvent
{
    private TriggeringObject? _subject;
    private TriggeringObject? _partner;
    private WatchedSubjectMatches _subjects;
    private WatchedSubjectMatches _opposite;

    internal Kind Kind { get; } = kind;
    internal Permanent Subject { get; } = subject;
    internal TriggeringAttack? Attack { get; } = attack;
    internal bool IsPair => opposite is not null;
    internal TriggeringObject NamedSubject => _subject ??= new(Subject, Subject.Ref);
    internal TriggeringObject? Partner => opposite is null ? null : _partner ??= new(opposite, opposite.Ref);

    internal bool MatchesSubject(WatchedSubject filter, Permanent? source, Player you) =>
        _subjects.For(filter, Subject, source, you, atDeclaration: true);

    internal bool MatchesOpposite(TriggerDef.BlockChange words, Permanent? source, Player you)
    {
        if (words.Opposite is not { } filter) return transition;
        if (opposite is not null)
            return _opposite.For(new(filter, TriggerPlayer.APlayer, false, null), opposite, source, you, atDeclaration: true);
        if (group is null || added is not null && !words.MatchesOpposite(added, source, you)) return false;
        foreach (var other in group)
            if (!ReferenceEquals(other, added) && words.MatchesOpposite(other, source, you)) return added is null;
        return added is not null;
    }
}
