using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>
    /// CR 603.2e, 701.26a. A real tap of the source, its host, or one matching permanent: it watches
    /// <see cref="PermanentTappedEvent"/>, which follows the state change, a tap paid during announcement
    /// included; the firing then waits for priority (CR 603.3b). It stamps the tapped incarnation. Tapping
    /// for mana is another trigger event (CR 106.12a).
    /// </summary>
    public sealed record BecomesTapped(string? PrintedReference = null, ObjectFilter? What = null,
        TriggerPlayer Whose = TriggerPlayer.APlayer, bool Another = false, string? Attached = null, bool SaysWhen = false)
        : TriggerDef
    {
        internal override Referent Referent => PrintedReference is not null ? Referent.Source : Referent.TriggeringPermanent;
        internal override string Words => BecomesTappedTriggerFamily.Subject(this) + BecomesTappedTriggerFamily.Verb;
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new TapWatch(this);
    }

    private sealed class TapWatch(BecomesTapped words) : ICopiableRulesTrigger
    {
        public Type EventType => typeof(PermanentTappedEvent);

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability)
        {
            if (occurrence is not PermanentTappedEvent tap) return false;
            var tapped = tap.Permanent;
            var source = ability.Source as Permanent;
            if (words.PrintedReference is not null)
            {
                if (!ReferenceEquals(source, tapped)) return false;
            }
            else
            {
                if (words.Attached is not null && !ReferenceEquals(source?.AttachedTo, tapped)) return false;
                if (words.Another && ReferenceEquals(source, tapped)) return false;
                var you = Triggers.You(ability, ability.Controller);
                var controller = tapped.Controller;
                if (words.Whose == TriggerPlayer.You && !ReferenceEquals(controller, you)
                    || words.Whose == TriggerPlayer.AnOpponent && !ContextOpponents.AreOpposed(you, controller)) return false;
                if (words.What is { } filter
                    && !LiveDefinition.Matches(filter, new LiveScope(source, you, tapped.ActiveEffects) { AtDeclaration = true }, tapped)) return false;
            }

            if (ability is TriggeredAbility firing) firing.SetTriggeringObject(tapped);
            return true;
        }
    }
}
