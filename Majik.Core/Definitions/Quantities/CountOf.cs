using Majik.Core.CardText;
using Majik.Core.Game;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>"The number of [group]": how many permanents <paramref name="Group"/> picks, counted once as the
    /// instruction is followed (CR 608.2h). The group is picked by <see cref="Affected.Each"/>, so there is no second
    /// way to count a battlefield.</summary>
    public sealed record CountOf(Affected.Each Group) : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => Group.Resolve(context).Count;

        internal override bool AboveZero(SpellEmptinessProbe probe) => Group.PicksAny(probe.Caster, probe.X ?? 0);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Group.SourceIn(writer) is { } group ? $"new QuantityDef.CountOf({group})" : null;
    }
}
