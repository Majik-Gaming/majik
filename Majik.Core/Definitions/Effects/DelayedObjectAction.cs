using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>At the next stated step, act once on the same objects named as this instruction resolves
    /// (CR 400.7, 511.2, 513.2, 603.7a–e). Only the original instruction can have targets (CR 115.1).</summary>
    public sealed record DelayedObjectAction(TokenFateAction Action, TokenFateTiming Timing, Seq<Affected> Subjects) : EffectDef
    {
        public bool TimingFirst { get; init; }
        public bool Plural { get; init; }

        internal override string? SelfWords => Subjects.OfType<Affected.ThisObject>().FirstOrDefault()?.SelfWords;
        internal override IEnumerable<LinkDef> Links => Subjects.SelectMany(subject => subject.Links);
        internal override int? JoinedTargetSlot => Subjects.OfType<Affected.Target>().FirstOrDefault()?.Slot;

        internal override void ProjectBoundStep(ref Players.Agents.BoundStepWorth worth) => worth.Depart(Action);

        public override RecipientChange? DescribeRecipientChange() =>
            Action == TokenFateAction.Destroy && Subjects is [Affected.Target target]
                ? new(target, Helps: false, Temporary: false, Destroys: true) : null;

        internal override EffectDef? AtJoinedTarget(int slot) => JoinedTargetSlot is null ? null
            : this with { Subjects = new Seq<Affected>(Subjects.Select(subject =>
                subject is Affected.Target target ? target with { Slot = slot } : subject)) };

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var subjects = Subjects.Select(subject => subject.SourceIn(writer)).ToArray();
            if (subjects.Any(subject => subject is null)) return null;
            var create = $"new EffectDef.DelayedObjectAction(TokenFateAction.{Action}, TokenFateTiming.{Timing}, Seq.Of<Affected>({string.Join(", ", subjects)}))";
            return create + ((TimingFirst, Plural) switch
            {
                (true, true) => " { TimingFirst = true, Plural = true }",
                (true, false) => " { TimingFirst = true }",
                (false, true) => " { Plural = true }",
                _ => "",
            });
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.SourceCard is not { } source) return ValueTask.CompletedTask;

            var named = new List<TriggeringObject>();
            foreach (var subject in Subjects)
            {
                var (card, reference) = subject is Affected.Target ? default : subject.NamedObject(context);
                if (card is not null && reference is { } original)
                    named.Add(new(card, original));
                else
                    foreach (var pick in subject.Resolve(context).OfType<Card>())
                        named.Add(new(pick, pick.Ref));
            }
            if (named.Count == 0) return ValueTask.CompletedTask;
            var originals = named.DistinctBy(item => item.Object).ToArray();
            var names = string.Join(" and ", originals.Select(item => item.Card.Name));
            var text = SliceInfo.Sentence(TokenFate.ActionWords(Action, Timing, names, originals.Length > 1, TimingFirst));
            DelayedActions.Schedule(context.Resolution, source, context.Controller,
                About.Objects(originals), Action, Timing, text);
            return ValueTask.CompletedTask;
        }
    }
}
