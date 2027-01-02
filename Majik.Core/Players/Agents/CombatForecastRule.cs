using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>A public combat preview provided by the event's trigger definition.</summary>
internal abstract class CombatForecastRule
{
    internal virtual bool ValuesDeclaration => false;
    /// <summary>What the whole declaration earns or costs, and what it changes about its attackers.</summary>
    internal virtual void AddDeclaration(TriggeredAbility trigger, Player actor, IReadOnlyList<AttackerDeclaration> attacks,
        IReadOnlyDictionary<object, List<AttackerDeclaration>>? targets, ref CombatForecastTally tally, ref Dictionary<Permanent, AttackChange>? changes) { }

    internal virtual bool IncludesOptional(EffectDef effect) => false;

    internal abstract void Project(Permanent subject, object side, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally);
}
