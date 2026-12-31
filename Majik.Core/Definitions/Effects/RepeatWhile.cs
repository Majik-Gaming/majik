using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Repeat an instruction after a matching result, with no choice to stop (CR 608.2c, 733.1b).
    /// On a match, the follow-up is attempted before the next pass (CR 609.3).</summary>
    public sealed record RepeatWhile(EffectDef Before, ResultAction Action, ActionResultCondition Condition,
        EffectDef OnMatch) : EffectDef
    {
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Before.CausesWatchedAction(trigger) || Action.CausesWatchedAction(trigger) || OnMatch.CausesWatchedAction(trigger);

        internal override string? SelfWords => OnMatch.SelfWords ?? Action.SelfWords ?? Before.SelfWords;

        internal override Cards.BotIntent Intent => Before.Intent;

        internal override IEnumerable<LinkDef> Links => Before.Links.Concat(Action.Links).Concat(OnMatch.Links);

        internal override TriggerOffer EventAmountNeeds => Before.EventAmountNeeds | Action.EventAmountNeeds | OnMatch.EventAmountNeeds;

        // The first pass is certain. Predicting another would require the identity of hidden cards.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Players.Player player) =>
            Before.CardsTakenFromLibrary(probe, player) + Action.CardsTakenFromLibrary(probe, player);

        public override bool TakesLife() => Before.TakesLife() || Action.TakesLife() || OnMatch.TakesLife();

        // Count the certain instructions. The matching result and any later passes are still unknown.
        public override int LifeChange(LibraryTakeProbe probe, Players.Player player) =>
            Before.LifeChange(probe, player) + Action.LifeChange(probe, player);

        internal override async ValueTask Resolve(EffectContext context)
        {
            do
            {
                await Before.Resolve(context).ConfigureAwait(false);
                var result = await Action.ResolveAction(context).ConfigureAwait(false);
                if (Condition.Match(result, context).Count == 0) return;
                await OnMatch.Resolve(context).ConfigureAwait(false);
            } while (!context.Controller.HasLost);
        }

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Before.SourceIn(writer) is { } first && Action.SourceIn(writer) is { } action
            && Condition.SourceIn(writer) is { } condition && OnMatch.SourceIn(writer) is { } match
                ? $"new EffectDef.RepeatWhile({first}, {action}, {condition}, {match})" : null;
    }
}
