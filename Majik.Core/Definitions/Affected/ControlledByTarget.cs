using Majik.Core.CardText;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>A group qualified by "target player controls" or "target opponent controls".
    /// Only the player is a target. Read the group relative to that player at resolution (CR 115.1, 608.2b, 608.2h).</summary>
    public sealed record ControlledByTarget(Each Group, int Slot) : Affected
    {
        internal override bool OnlyWhileACreature => false;

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Target(Slot) is Player { IsInGame: true } player ? Group.Resolve(context, player) : [];

        internal override string? SourceIn(DefinitionSourceWriter writer) => Group.SourceIn(writer) is { } group
            ? $"new Affected.ControlledByTarget({group}, {DefinitionLiterals.Number(Slot)})" : null;
    }
}
