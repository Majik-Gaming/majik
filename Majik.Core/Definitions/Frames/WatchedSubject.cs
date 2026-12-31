using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>The subject of a witnessed event, evaluated using the object's event-time view (CR 603.2, 603.10a).</summary>
internal readonly record struct WatchedSubject(ObjectFilter What, TriggerPlayer Whose, bool Another, Affected.AttachedHost? Host)
{
    internal bool Includes(Permanent subject, Permanent? source, Player you) =>
        (Host is null || ReferenceEquals(source?.AttachedTo, subject))
        && (!Another || !ReferenceEquals(subject, source))
        && Whose switch
        {
            TriggerPlayer.You => ReferenceEquals(subject.Controller, you),
            TriggerPlayer.AnOpponent => ContextOpponents.AreOpposed(you, subject.Controller),
            _ => true,
        };

    internal bool Matches(Permanent subject, Permanent? source, Player you, bool atDeclaration = false) =>
        Includes(subject, source, you) && MatchesFilter(subject, source, you, atDeclaration);

    internal bool MatchesFilter(Permanent subject, Permanent? source, Player you, bool atDeclaration) =>
        LiveDefinition.Matches(What, new LiveScope(source, you, source?.ActiveEffects ?? subject.ActiveEffects)
            { AtDeclaration = atDeclaration }, subject);
}
