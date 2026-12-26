using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Game;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"End the turn." (CR 725.1) and "if it's a combat phase, you may end the combat phase" (CR 725.2): the one
    /// operation of <see cref="EndPeriod"/>. With <see cref="May"/>, its controller is asked as it resolves, and only while
    /// there is a combat phase to end (CR 608.2d, 725.2g). What follows it in the same spell is still done
    /// (CR 608.2c).</summary>
    public sealed record EndThePeriod(EndedPeriod Period, bool May = false) : EffectDef
    {
        // A bot ends an opponent's turn to stop an attack; nothing else it can see makes it worth casting.
        public override CastMoment? DescribeCastMoment() => new(CastNeed.OpposingAttack, null);

        internal override BotIntent Intent => BotIntent.Protection;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.Game", $"new EffectDef.EndThePeriod(EndedPeriod.{Period}{(May ? ", May: true" : "")})");

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            if (May && !await AsksToAsync(context).ConfigureAwait(false)) return;
            await EndPeriod.RunAsync(resolution, Period).ConfigureAwait(false);
        }

        private async Task<bool> AsksToAsync(EffectContext context)
        {
            var resolution = context.Resolution;
            if (Period == EndedPeriod.CombatPhase && !EndPeriod.IsCombatPhase(resolution)) return false;
            var you = context.Controller;
            // Public information only: a bot escapes an attack on it and keeps every other combat.
            var intent = you.Game?.Combat?.AttackingCreatures(you).Count > 0 ? BotIntent.Protection | BotIntent.Buff
                : BotIntent.BenefitsOpponent;
            return await resolution.Decisions.MayAsync(you, resolution.Game,
                Period == EndedPeriod.Turn ? "End the turn?" : "End the combat phase?", intent,
                resolution.Source?.Name, resolution.Ct).ConfigureAwait(false);
        }
    }
}
