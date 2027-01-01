using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Game;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Phase out the named permanents in one event (CR 702.26b, g, h).
    /// The stack rechecks announced targets before this instruction resolves (CR 608.2b).
    /// A joined source is affected only if it is still the same present object (CR 400.7).</summary>
    public sealed record PhaseOut(Affected Who) : EffectDef
    {
        internal override int CoinFlipPositionValue(GameContext game, ICard source) =>
            Who is Affected.ThisObject && source is Permanent own && Players.Agents.SacrificeSituation.IsDoomed(own)
                ? Players.Agents.SacrificeTradePolicy.GiveUpValue(own) : 0;

        internal override int? JoinedTargetSlot => (Who as Affected.Target)?.Slot;

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who is Affected.Target { JoinedSource: { } source } target)
            {
                var slot = DefinitionLiterals.Number(target.Slot);
                var several = target.Distributive ? ", Distributive: true" : "";
                var prose = target.NoEach ? " { NoEach = true }" : "";
                return $"new EffectDef.PhaseOut(new Affected.Target({slot}{several}, JoinedSource: {source.SourceIn(writer)}){prose})";
            }
            return Who.SourceIn(writer) is { } who ? $"new EffectDef.PhaseOut({who})" : null;
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            var named = Who.Resolve(context);
            if (named.Count != 0) PhaseGroups.Apply(named.OfType<Permanent>().ToArray(), []);
            return ValueTask.CompletedTask;
        }
    }
}
