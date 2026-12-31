using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>A public combat preview provided by the event's trigger definition.</summary>
internal abstract class CombatForecastRule
{
    internal virtual bool ValuesDeclaration => false;
    internal virtual int DeclarationValue(TriggeredAbility trigger, Player actor,
        IReadOnlyList<AttackerDeclaration> attacks, Dictionary<object, int> targets,
        ref Dictionary<Permanent, (int Power, int Toughness)>? changes) => 0;

    internal virtual bool IncludesOptional(EffectDef effect) => false;

    internal abstract void Project(Permanent subject, object side, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally);
}
