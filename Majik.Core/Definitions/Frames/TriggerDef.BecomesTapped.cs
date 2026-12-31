using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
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
        internal override Players.Agents.CombatForecastRule? CombatForecast =>
            Attached is null ? null : Players.Agents.TappedHostValue.Instance;

        internal bool NamesControllerAs(string words) => Attached switch
        {
            "enchanted land" => words == "that land's controller",
            "enchanted creature" or "equipped creature" => words == "that creature's controller",
            "enchanted artifact" => words == "that artifact's controller",
            _ => false,
        };
    }

    private sealed class TapWatch(BecomesTapped words) : ICopiableRulesTrigger
    {
        private readonly WatchedSubject _subject = new(words.What ?? ObjectFilter.Any, words.Whose, words.Another,
            words.Attached is null ? null : new Affected.AttachedHost(
                words.Attached == "equipped creature" ? Attachment.Equipped : Attachment.Enchanted));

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
            else if (!_subject.Matches(tapped, source, Triggers.You(ability, ability.Controller), atDeclaration: true))
                return false;

            if (ability is TriggeredAbility firing) firing.SetTriggeringObject(tapped);
            return true;
        }
    }
}
