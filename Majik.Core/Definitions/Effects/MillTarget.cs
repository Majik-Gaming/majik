using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The named player mills the amount evaluated at resolution (CR 608.2b, 608.2h, 701.17).
    /// Apart from <see cref="Mill"/>, which has no target and which the bots judge as a mill of their own library.</summary>
    internal sealed record MillTarget(Affected.Target Who, QuantityDef Count) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Mill;
        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            !probe.DrawsOnly && probe.Targeted.Contains(player) ? Math.Max(0, Count.Evaluate(probe.Context())) : 0;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Who.SourceIn(writer) is { } target
            && Count.SourceIn(writer) is { } count ? $"new EffectDef.MillTarget({target}, {count})" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var players = Who.Resolve(context).OfType<Player>().ToArray();
            if (players.Length != 0) MillAction.ApplyAll(players, Count.Evaluate(context));
            return ValueTask.CompletedTask;
        }
    }
}
