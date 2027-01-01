using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.7a–e. The verb and timing are shared with entry and token riders; the enclosing
/// ability supplies the source, event object and target slots.</summary>
internal sealed class DelayedObjectActionRow : TriggerInstructionRow
{
    internal const string Partition = "delayed-object-action";
    internal const string CombatTriggerProof = "delayed-combat-action";
    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.DelayedObjectAction),
        InstructionHost.Trigger | InstructionHost.Activation, [])
    {
        Candidate = HasInstructionWords,
    };

    internal override InstructionHost JoinedHosts => InstructionHost.Activation | InstructionHost.Trigger;
    internal override IReadOnlyList<string> JoinedWords { get; } =
        [TokenFate.EndOfCombat, TokenFate.NextEndStep, TokenFate.YourNextEndStep];

    internal static bool HasInstructionWords(ReadOnlySpan<char> words) =>
        TokenFateWords.TryReadInstruction(words.TrimEnd('.'), out _, out _, out _, out _, out _);
    internal override bool Joins(EffectDef effect) => Matches(effect);
    internal override int? TargetSlot(EffectDef effect) => effect.JoinedTargetSlot;
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) => ReadInstruction(phrase, grammar);
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        (trigger is TriggerDef.AttacksSelf or TriggerDef.AttacksOrBlocksSelf or TriggerDef.BlocksCreatureSelf
            or TriggerDef.BlockChange or TriggerDef.ObjectAttacks { Host: not null })
        && ((EffectDef.DelayedObjectAction)effect).Subjects.All(subject => AttachmentNamed(subject) switch
        {
            Attachment attachment => trigger is TriggerDef.ObjectAttacks { Host: { Attachment: var host } }
                && host == attachment,
            _ => true,
        })
        && ((EffectDef.DelayedObjectAction)effect).Subjects.OfType<Affected.TriggeringPermanent>()
            .All(subject => subject.PrintedReference switch
            {
                "that Wall" =>
                    trigger is TriggerDef.BlockChange { PerPair: true, Opposite: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Wall } },
                "the other creature" => trigger is TriggerDef.BlockChange { PerPair: true },
                _ => true,
            });

    internal override bool Records(EffectDef effect) => effect is EffectDef.DelayedObjectAction;
    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override TriggerOffer Needs(EffectDef effect) =>
        ((EffectDef.DelayedObjectAction)effect).Subjects.Aggregate(TriggerOffer.None, (offers, subject) =>
            offers | (subject.AsAntecedent switch
            {
                Referent.Source => AttachmentNamed(subject) is not null ? TriggerOffer.Source : Changes(subject),
                Referent.TriggeringPermanent => TriggerOffer.Object | TriggerOffer.BattlefieldCreature,
                _ when subject is Affected.AttachedHost => TriggerOffer.Host,
                _ => TriggerOffer.None,
            }));

    // CR 301.5f, 303.4m: the attack names the host as "it". Only explicit attachment words name the source here.
    private static Attachment? AttachmentNamed(Affected subject) =>
        (subject as Affected.ThisObject)?.PrintedReference switch
        {
            "this Aura" => Attachment.Enchanted,
            "this Equipment" => Attachment.Equipped,
            _ => null,
        };

    internal static bool HasCombatTriggerProof(TriggeredAbilityDef frame) =>
        IsProvedDelay(frame.Effect)
        || frame is { When: TriggerDef.AttacksSelf, Effect: EffectDef.Instructions { Steps: [_, var last] } }
            && IsProvedDelay(last);

    private static bool IsProvedDelay(EffectDef effect) => effect is EffectDef.DelayedObjectAction
        { Timing: TokenFateTiming.EndOfCombat } or EffectDef.DelayedObjectAction
        { Timing: TokenFateTiming.NextEndStep, Action: TokenFateAction.Sacrifice, Subjects: [Affected.ThisObject] };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        ((EffectDef.DelayedObjectAction)effect).JoinedTargetSlot is null ? targets.Count == 0 : Several(targets, ZoneType.Battlefield);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReadInstruction(phrase, session);

    internal static EffectDef.DelayedObjectAction? ReadInstruction(Phrase phrase, IGrammar grammar,
        Affected? earlier = null, string? earlierWord = null)
    {
        if (!TokenFateWords.TryReadInstruction(phrase.Text, out var action, out var timing,
                out var timingFirst, out var words, out var plural)) return null;
        // The established end-of-combat sacrifice row handles the bare pronoun on the source's own event.
        if (action == TokenFateAction.Sacrifice && timing == TokenFateTiming.EndOfCombat
            && !timingFirst && words.SequenceEqual("it") && earlier is null)
            return null;

        var nouns = words.ToString().Split(" and ", StringSplitOptions.None);
        if (nouns is not ([_] or [_, _]) || action == TokenFateAction.ReturnToHand && plural != (nouns.Length == 2)
            || action == TokenFateAction.PutOnTop && nouns.Length != 1) return null;
        var subjects = new List<Affected>(nouns.Length);
        foreach (var noun in nouns)
        {
            var subject = noun == earlierWord ? earlier : ReadSubject(phrase, grammar, noun);
            if (subject is null || subjects.Contains(subject)) return null;
            subjects.Add(subject);
        }
        if (subjects.OfType<Affected.Target>().Count() > 1) return null;
        return new(action, timing, new Seq<Affected>(subjects)) { TimingFirst = timingFirst, Plural = plural };
    }

    private static Affected? ReadSubject(Phrase phrase, IGrammar grammar, string noun) => noun switch
    {
        "it" when phrase.Referent == Referent.Source => new Affected.ThisObject(noun),
        "it" or "that creature" or "the other creature" or "that Wall" when phrase.Referent == Referent.TriggeringPermanent
            => new Affected.TriggeringPermanent(noun),
        "equipped creature" or "enchanted creature" => grammar.Read<Affected.AttachedHost>(NodeKind.Filter, phrase with { Text = noun }),
        _ when SelfReference.IsWholeReference(noun, phrase.Card) => new Affected.ThisObject(noun),
        _ => RemovalPhrase.Read(phrase, noun, grammar),
    };

    internal override string Render(EffectDef effect, IRenderer renderer) =>
        Print((EffectDef.DelayedObjectAction)effect, renderer);

    internal static string Print(EffectDef.DelayedObjectAction effect, IRenderer renderer, string? earlierWord = null)
    {
        var subject = string.Join(" and ", effect.Subjects.Select(who => who.DelayedWords(renderer, earlierWord)));
        return TokenFate.ActionWords(effect.Action, effect.Timing, subject, effect.Plural, effect.TimingFirst);
    }
}
