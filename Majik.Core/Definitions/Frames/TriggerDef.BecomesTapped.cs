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
    /// CR 603.2e, 701.26a, 701.26b. A real tap, or with <paramref name="Untapped"/> a real untap, of the source, its
    /// host, or one matching permanent: it watches <see cref="PermanentTappedEvent"/> or
    /// <see cref="PermanentUntappedEvent"/>, which follow the state change, a price paid during announcement included
    /// (CR 107.6); the firing then waits for priority (CR 603.3b). A permanent that entered that way, or that a stun
    /// counter kept tapped (CR 122.1d), did not become so. The untap step's untaps wait for the upkeep
    /// (CR 502.4, 503.1a). It stamps the incarnation that changed. Tapping for mana is another trigger event
    /// (CR 106.12a).
    /// </summary>
    public sealed record BecomesTapped(string? PrintedReference = null, ObjectFilter? What = null,
        TriggerPlayer Whose = TriggerPlayer.APlayer, bool Another = false, string? Attached = null, bool SaysWhen = false,
        bool Untapped = false) : TriggerDef
    {
        internal OptionalPriceKind? PaidPrice { get; init; }

        internal override Referent Referent => PrintedReference is not null ? Referent.Source : Referent.TriggeringPermanent;
        internal override string Words => BecomesTappedTriggerFamily.Subject(this) + BecomesTappedTriggerFamily.VerbOf(this);
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new TapWatch(this);
        internal override Players.Agents.CombatForecastRule? CombatForecast =>
            Attached is null || Untapped ? null : Players.Agents.TappedHostValue.Instance;

        /// <summary>Whether it watches a tap of the permanent's host, which a tap for mana makes too.</summary>
        internal bool WatchesHostTaps => Attached is not null && !Untapped;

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

        public Type EventType => words.Untapped ? typeof(PermanentUntappedEvent) : typeof(PermanentTappedEvent);

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability)
        {
            var tapped = words.Untapped ? (occurrence as PermanentUntappedEvent)?.Permanent
                : (occurrence as PermanentTappedEvent)?.Permanent;
            if (tapped is null) return false;
            if (words.PaidPrice is { } price && (occurrence as PermanentTappedEvent)?.PaidPrice != price) return false;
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
