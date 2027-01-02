using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>A group qualified by "target player controls" or "target opponent controls", or by "that player or that
    /// planeswalker's controller controls" after a target of either kind. Only the player or planeswalker is a target.
    /// Read the group relative to that player, or to the planeswalker's controller, at resolution (CR 115.1, 608.2b,
    /// 608.2h).</summary>
    public sealed record ControlledByTarget(Each Group, int Slot) : Affected
    {
        public bool AlsoYou { get; init; }

        internal override int? TargetSlot => Slot;

        internal override Affected AtTargetSlot(int slot) => this with { Slot = slot };

        internal override bool OnlyWhileACreature => false;

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Target(Slot) switch
            {
                Player { IsInGame: true } player => AlsoYou && player != context.Controller
                    ? [.. Group.Resolve(context, context.Controller), .. Group.Resolve(context, player)]
                    : Group.Resolve(context, player),
                Permanent { Controller: { IsInGame: true } controller } => Group.Resolve(context, controller),
                _ => [],
            };

        internal override string? SourceIn(DefinitionSourceWriter writer) => Group.SourceIn(writer) is { } group
            ? $"new Affected.ControlledByTarget({group}, {DefinitionLiterals.Number(Slot)})"
                + (AlsoYou ? " { AlsoYou = true }" : "") : null;
    }
}
