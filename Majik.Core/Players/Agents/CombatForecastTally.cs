using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

internal record struct CombatForecastTally(int LifeCost, int DefenderPressure, int SubjectDamage, bool Deathtouch)
{
    internal int OpponentReward { get; set; }

    internal readonly bool Removes(Permanent subject) => SubjectDamage > 0
        && (Deathtouch || SubjectDamage + subject.MarkedDamage >= subject.GetEffectiveToughness())
        && !CombatAbilities.HasIndestructible(subject) && !IndestructibleGrantRegistry.HasGrantedIndestructible(subject);
}
