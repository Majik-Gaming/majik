using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"End the turn." (CR 725.1): the one operation of <see cref="EndPeriod"/>. What follows it in the same spell
    /// is still done (CR 608.2c).</summary>
    public sealed record EndThePeriod(EndedPeriod Period) : EffectDef
    {
        // A bot ends an opponent's turn to stop an attack; nothing else it can see makes it worth casting.
        public override CastMoment? DescribeCastMoment() => new(CastNeed.OpposingAttack, null);

        internal override BotIntent Intent => BotIntent.Protection;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.Game", $"new EffectDef.EndThePeriod(EndedPeriod.{Period})");

        internal override async ValueTask Resolve(EffectContext context) =>
            await EndPeriod.RunAsync(context.Resolution, Period).ConfigureAwait(false);
    }
}
