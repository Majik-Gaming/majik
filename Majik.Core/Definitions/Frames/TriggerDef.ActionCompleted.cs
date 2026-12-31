using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public enum WatchedAction { Surveil, ScryOrSurveil, Explore, Connive }

public abstract partial record TriggerDef
{
    /// <summary>CR 603.2, 701.22d, 701.25d, 701.44b–c, 701.50f. Watch the completed action once. For a creature
    /// action, the event's subject is the creature that acted, including its original incarnation if it left.</summary>
    public sealed record ActionCompleted(WatchedAction Action) : TriggerDef
    {
        internal bool NamesCreature => Action is WatchedAction.Explore or WatchedAction.Connive;
        internal override string Words => ActionCompletedTriggerFamily.WordsOf(Action);
        internal override Referent Referent => NamesCreature ? Referent.TriggeringPermanent : Referent.None;
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new ActionWatch(this, builtFor);

        internal bool Watches(string action) => Action switch
        {
            WatchedAction.Surveil => action == KeywordActionFamilies.Surveil,
            WatchedAction.ScryOrSurveil => action is KeywordActionFamilies.Scry or KeywordActionFamilies.Surveil,
            WatchedAction.Explore => action == KeywordActionFamilies.Explore,
            WatchedAction.Connive => action == KeywordActionFamilies.Connive,
            _ => false,
        };
    }

    private sealed class ActionWatch(ActionCompleted words, Player builtFor) : ICopiableRulesTrigger
    {
        public Type EventType => typeof(KeywordActionEvent);

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability)
        {
            if (occurrence is not KeywordActionEvent completed || !words.Watches(completed.Action)
                || !ReferenceEquals(completed.Player, Triggers.You(ability, builtFor))) return false;

            if (!words.NamesCreature) return true;
            if (completed.Subject is not { } subject || completed.Objects is not [Permanent creature]
                || ObjectViews.EntrantBodyOf(creature, subject).Power is null) return false;

            if (ability is TriggeredAbility firing) firing.SetTriggeringObject(creature, subject);
            return true;
        }
    }
}
