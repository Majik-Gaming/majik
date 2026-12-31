using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>One directly attacked player or planeswalker, with only that target's declared attackers (CR 508.3b, 508.3e).</summary>
internal sealed class AttackedTargetEvent(AttackersDeclaredEvent declaration, object target, ImmutableArray<TriggeringObject> attackers)
    : GameEvent
{
    internal AttackersDeclaredEvent Declaration { get; } = declaration;
    internal object Target { get; } = target;
    internal ImmutableArray<TriggeringObject> Attackers { get; } = attackers;

    internal static IEnumerable<AttackedTargetEvent> Of(AttackersDeclaredEvent declaration,
        IReadOnlyList<AttackerDeclaration> attackers)
    {
        var groups = new Dictionary<object, ImmutableArray<TriggeringObject>.Builder>(ReferenceEqualityComparer.Instance);
        foreach (var attack in attackers)
        {
            var target = attack.DefendingPlayerOrPlaneswalker;
            if (target is not Players.Player && target is not Permanent { IsBattle: false }) continue;
            if (!groups.TryGetValue(target, out var group))
                groups.Add(target, group = ImmutableArray.CreateBuilder<TriggeringObject>());
            group.Add(new(attack.Attacker, attack.Attacker.Ref));
        }
        foreach (var (target, group) in groups)
            yield return new AttackedTargetEvent(declaration, target, group.ToImmutable());
    }
}
