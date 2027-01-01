using Majik.Core.Abilities;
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
    public enum BlockEventKind { Blocks, BecomesBlocked, Either, AttacksOrBlocks, Unblocked }

    /// <summary>CR 509.3a-g. A combatant, optionally qualified by one or more creatures on the other side of its block.</summary>
    public sealed record BlockChange(BlockEventKind Kind, ObjectFilter What, TriggerPlayer Whose = TriggerPlayer.APlayer,
        string? PrintedReference = null) : TriggerDef
    {
        public Affected.AttachedHost? Host { get; init; }
        public ObjectFilter? Opposite { get; init; }
        public bool PerPair { get; init; }
        public bool Another { get; init; }
        public bool SaysWhen { get; init; }

        internal override string Words => BlockChangeTriggerFamily.Body(this);
        internal override Referent Referent => PrintedReference is not null ? Referent.Source : Referent.TriggeringPermanent;
        internal override Referent ReferentInInstruction(string words) =>
            PerPair && PrintedReference is not null
                && (words.StartsWith("that creature", StringComparison.Ordinal)
                    || words.StartsWith("have that creature ", StringComparison.Ordinal)
                    || words == "exile that creature"
                    || TokenFateWords.TryReadInstruction(words, out _, out _, out _, out var subject, out _)
                        && (subject is "that creature" or "the other creature" || subject.StartsWith("that ", StringComparison.Ordinal)))
                ? Referent.TriggeringPermanent : Referent;

        internal override Players.Agents.CombatForecastRule CombatForecast => Players.Agents.BlockChangeValue.Instance;
        internal WatchedSubject Subject => new(What, Whose, Another, Host);

        // Most attachment instructions name their bearer. This form instead holds the paired attacker.
        internal bool NamesPartner(EffectDef? effect) => PrintedReference is not null
            || PerPair && effect is EffectDef.DelayedObjectAction delay
                && delay.Subjects.Any(subject => subject is Affected.TriggeringPermanent
                    { PrintedReference: "the other creature" or "that creature" or "that Wall" })
            || Host is not null && effect is EffectDef.DoesNotUntapNextStep
            { Who: Affected.TriggeringPermanent { PrintedReference: "that creature" } };

        internal bool Includes(BlockEventKind kind) => Kind == kind
            || Kind == BlockEventKind.Either && kind is BlockEventKind.Blocks or BlockEventKind.BecomesBlocked
            || Kind == BlockEventKind.AttacksOrBlocks && kind == BlockEventKind.Blocks;

        internal bool IncludesSubject(Permanent subject, Permanent? source, Player you) =>
            (PrintedReference is null || ReferenceEquals(subject, source)) && Subject.Includes(subject, source, you);

        internal bool MatchesOpposite(Permanent other, Permanent? source, Player you) =>
            Opposite is null || LiveDefinition.Matches(Opposite,
                new LiveScope(source, you, source?.ActiveEffects ?? other.ActiveEffects) { AtDeclaration = true }, other);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new BlockChangeCondition(this);
    }

    internal sealed class BlockChangeCondition(BlockChange words) : ICopiableRulesTrigger
    {
        public Type EventType => words.Kind == BlockEventKind.AttacksOrBlocks ? typeof(GameEvent) : typeof(BlockChangeEvent);

        ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent occurrence) => occurrence is BlockChangeEvent
            || words.Kind == BlockEventKind.AttacksOrBlocks && occurrence is CreatureAttacksEvent
            ? ZoneTriggerTiming.Ordinary : ZoneTriggerTiming.Inapplicable;

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability)
        {
            var source = ability.Source as Permanent;
            var you = Triggers.You(ability, ability.Controller);
            if (words.Kind == BlockEventKind.AttacksOrBlocks && occurrence is CreatureAttacksEvent attack)
            {
                if (!words.IncludesSubject(attack.Attacker, source, you) || !attack.MatchesSubject(words.Subject, source, you))
                    return false;
                if (ability is TriggeredAbility firing) firing.SetTriggeringObject(attack.Subject);
                return true;
            }

            if (occurrence is not BlockChangeEvent block || !words.Includes(block.Kind) || words.PerPair != block.IsPair
                || !words.IncludesSubject(block.Subject, source, you) || !block.MatchesSubject(words.Subject, source, you)
                || !block.MatchesOpposite(words, source, you)) return false;

            if (ability is TriggeredAbility fired)
            {
                // A self trigger can name the other creature explicitly. “It” in the ordinary self
                // instruction still names the source (CR 201.5), and an aggregate names no arbitrary partner.
                fired.SetTriggeringObject(words.NamesPartner(fired.Definition?.Effect) && block.Partner is { } partner
                    ? partner : block.NamedSubject);
            }
            return true;
        }
    }
}
