using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

internal record struct CombatForecastTally(int LifeCost, int DefenderPressure, int SubjectDamage, bool Deathtouch)
{
    internal int InstructionValue { get; set; }
    internal HashSet<Permanent>? UntappedAttackers { get; set; }
    /// <summary>The part of <see cref="InstructionValue"/> that depends on who is attacked, so it chooses the player.</summary>
    internal int AimValue { get; set; }

    /// <summary>What counters take from the attacker's toughness; indestructible doesn't help against it (CR 702.12b, 704.5f).</summary>
    internal int ToughnessLost { get; set; }

    /// <summary>The attack itself destroys the attacker (CR 701.8a), before combat damage.</summary>
    internal bool Destroyed { get; set; }

    internal readonly bool RewardsAttack => DefenderPressure + InstructionValue > 0;

    internal readonly bool Removes(Permanent subject) => ToughnessLost > 0 && ToughnessLost >= subject.GetEffectiveToughness()
        || (Destroyed || SubjectDamage > 0 || ToughnessLost > 0)
        && (Destroyed || Deathtouch || SubjectDamage + ToughnessLost + subject.MarkedDamage >= subject.GetEffectiveToughness())
        && !CombatAbilities.HasIndestructible(subject) && !IndestructibleGrantRegistry.HasGrantedIndestructible(subject);
}
