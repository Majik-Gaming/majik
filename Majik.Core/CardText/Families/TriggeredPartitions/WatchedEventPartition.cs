using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Whenever [an object does something], [effect]" (CR 603.2): the product of the event rows and instruction rows
/// (<see cref="TriggerProduct"/>, the files of <c>TriggeredRows</c>). A new event or instruction is one row with its game.
/// No event row offers the object the event happened to yet. A pair the older frame proof
/// (<see cref="TriggeredLineFamily.ProvedBefore"/>) or another partition proves stays there. Joined and targeted
/// instructions are other items'.
/// </summary>
internal sealed class WatchedEventPartition : TriggeredLinePartition
{
    internal const string Name = "watched-event";
    private const string MayWords = "you may ";

    internal override string Id => Name;

    internal static bool Watches(TriggerDef trigger) => TriggerProduct.EventOf(trigger) is not null;

    // An event no other reader has reserves every frame of a row's record, proved or not. The others have several owners,
    // so the product owns a frame only where the rows allow it and nothing older proves it.
    internal override bool Owns(TriggeredAbilityDef frame)
    {
        if (TriggerProduct.EventOf(frame.When) is not { } on) return false;
        var mine = on.ReservesRecords
            ? TriggerProduct.IsRecord(frame.Effect)
            : TriggerProduct.InstructionOf(frame.Effect) is { } then && TriggerProduct.Allows(on, frame.When, then, frame.Effect);
        return mine && !TriggeredLineFamily.ProvedBefore(frame)
            && !All.Any(partition => partition != this && partition.Owns(frame));
    }

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    private static bool Matches(TriggeredAbilityDef frame) =>
        frame is { Targets.Count: 0, If: null, RequiredAnchor: null }
        && TriggerProduct.EventOf(frame.When) is { } on && frame.FunctionsIn == on.FunctionsIn
        && TriggerProduct.InstructionOf(frame.Effect) is { } then && TriggerProduct.Allows(on, frame.When, then, frame.Effect)
        && (!frame.Optional || then.MayBeOptional(frame.Effect));

    internal static (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? Read(
        Phrase phrase, Grammar.Session session, TriggerDef trigger, string effect, string? word)
    {
        var optional = effect.StartsWith(MayWords, StringComparison.Ordinal);
        var words = optional ? effect[MayWords.Length..] : effect;
        var read = TriggerProduct.ReadOwnWords(new Phrase(words, phrase.Card, trigger.Referent), session)
            ?? session.Read<EffectDef>(NodeKind.Effect, new Phrase(words, phrase.Card, trigger.Referent))
            ?? session.Read<EffectDef>(NodeKind.Effect, new Phrase(SliceInfo.Sentence(words), phrase.Card, trigger.Referent));
        if (read is null || session.Targets.Count != 0) return null;
        var frame = new TriggeredAbilityDef(trigger, read) { Word = word, Optional = optional };
        return Matches(frame) ? (frame, []) : null;
    }
}
