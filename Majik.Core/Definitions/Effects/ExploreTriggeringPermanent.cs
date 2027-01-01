using Majik.Core.CardText;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// CR 701.44. The source, a permanent named by the firing, or a legal target (CR 608.2b) explores. Every
    /// repetition names the exact same object: it and its last controller stay the explorer after it leaves
    /// (CR 400.7, 701.44c).
    /// </summary>
    internal sealed record ExploreTriggeringPermanent(Affected? Who = null, int Count = 1) : EffectDef
    {
        private static readonly Affected EventObject = new Affected.TriggeringPermanent();

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            trigger.Watches(KeywordActionFamilies.Explore);

        internal override string? SelfWords => Who?.SelfWords;

        internal override int AttackInstructionValue(in AttackInstructionWorth worth) =>
            Who is Affected.ThisObject ? worth.ForController(2 * Count) : 0;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var who = Who?.SourceIn(writer) ?? (Who is null && Count != 1 ? "null" : null);
            if (Who is not null && who is null) return null;
            return $"new EffectDef.ExploreTriggeringPermanent({who}{(Count == 1 ? "" : $", Count: {Count}")})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var (card, subject) = (Who ?? EventObject).NamedObject(context);
            if (card is null || subject is not { } exact) return;

            for (var i = 0; i < Count; i++)
                await ExploreAction.ExploreAsync(card, exact, context.Resolution).ConfigureAwait(false);
        }
    }
}
