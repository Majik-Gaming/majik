using Majik.Core.Game;
using Majik.Core.Spells;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>The X a bot may announce for a spell that targets "spell with mana value X" (CR 107.3a, 601.2b-c): only one that
/// names a spell it wants countered, since X is chosen before the target.</summary>
internal static class AimedByXPolicy
{
    /// <summary><paramref name="effects"/> asked together with the targets: with no target for the X, the spell does
    /// nothing (CR 608.2b). The same function when no target reads X.</summary>
    internal static Func<SpellEmptinessProbe, bool>? With(
        IReadOnlyList<TargetSpec> targets, Func<SpellEmptinessProbe, bool>? effects)
    {
        SpellSelector[] aimed = [.. targets.Where(spec => spec.Min > 0).Select(spec => spec.Filter).OfType<SpellSelector>()
            .Where(spells => spells.ReadsX)];
        return aimed.Length == 0 ? effects
            : probe => aimed.All(spells => Names(spells, probe)) && effects?.Invoke(probe) != false;
    }

    private static bool Names(SpellSelector spells, SpellEmptinessProbe probe) =>
        probe.Ctx.Stack.GetAll().OfType<ISpell>().Any(spell => !ReferenceEquals(spell.Controller, probe.Caster)
            && TargetPoolDefaults.IsCounterable(spell) && spells.Matches(spell, probe.Caster, probe.X));
}
