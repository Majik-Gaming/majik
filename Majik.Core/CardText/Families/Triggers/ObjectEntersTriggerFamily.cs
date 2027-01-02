using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Whenever [this creature or] [a|an|another] [permanent] [you control] enters [under your control]" and "Whenever one or more
/// [permanents] [you control] enter" (CR 603.6a, 603.2c): once for each permanent that enters, or once for those that enter
/// together. The permanent is read by <see cref="PermanentPhrase"/>, the one reader of these words; this family reads only what
/// is around it: the source named beside it, "one or more", and where the controller is said.
/// </summary>
public sealed class ObjectEntersTriggerFamily : INodeFamily<TriggerDef.ObjectEnters>
{
    private const string Whenever = "Whenever ";
    private const string When = "When ";
    private const string OrAnother = " or another ";
    private const string OneOrMore = "one or more ";
    internal const string Other = "other ";

    public string Id => "trigger.object-enters";

    public NodeKind Kind => NodeKind.Trigger;

    public Type NodeType => typeof(TriggerDef.ObjectEnters);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.1", "CR 603.6a", "CR 603.2c", "CR 603.2", "CR 109.5", "CR 102.3", "CR 201.5");

    public TriggerDef.ObjectEnters? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        var saysWhen = text.StartsWith(When, StringComparison.Ordinal);
        if (!saysWhen && !text.StartsWith(Whenever, StringComparison.Ordinal)) return null;
        var rest = text[(saysWhen ? When.Length : Whenever.Length)..];

        // "enters" or "enter", then where the controller is said when it is not in the noun phrase.
        var plural = rest.StartsWith(OneOrMore, StringComparison.Ordinal);
        if (saysWhen && plural) return null;
        var verb = plural ? " enter" : " enters";
        var at = rest.LastIndexOf(verb, StringComparison.Ordinal);
        if (at <= 0) return null;
        var subject = rest[..at];
        if (!TryUnder(rest[(at + verb.Length)..], out var placed)) return null;
        if (plural) subject = subject[OneOrMore.Length..];

        string? self = null;
        if (!plural && subject.IndexOf(OrAnother, StringComparison.Ordinal) is var join and > 0)
        {
            self = subject[..join];
            if (self == WholeLineFamily.OwnName || !SelfReference.IsWholeReference(self, phrase.Card)) return null;
            subject = subject[(join + " or ".Length)..];
        }

        var other = plural && subject.StartsWith(Other, StringComparison.Ordinal);
        if (other) subject = subject[Other.Length..];
        if (PermanentPhrase.Read(subject, phrase.Card, plural, either: true) is not { } read
            || other && !ObjectEntersWords.BaseSizedCreatures(read.What)) return null;
        if (self is not null && !read.Another) return null;
        var whose = read.Whose;
        if (placed is { } after)
        {
            // The controller is said in one place: after the verb or in the noun phrase.
            if (whose != TriggerPlayer.APlayer) return null;
            whose = after;
        }

        return new TriggerDef.ObjectEnters(whose, read.What, read.Another || other, OrSelf: self is not null, OneOrMore: plural,
            PrintedReference: self, Under: placed is not null) { SaysWhen = saysWhen };
    }

    public string Render(TriggerDef.ObjectEnters node, IRenderer renderer) =>
        (node.SaysWhen ? When : Whenever)
        + (ObjectEntersWords.Of(node) ?? throw new InvalidOperationException($"{Id} does not write {node}."));

    // Nothing after the verb, " under your control" or " under an opponent's control"; false for any other words.
    private static bool TryUnder(string tail, out TriggerPlayer? whose)
    {
        whose = tail switch { ObjectEntersWords.UnderYou => TriggerPlayer.You, ObjectEntersWords.UnderOpponent => TriggerPlayer.AnOpponent, _ => null };
        return tail.Length == 0 || whose is not null;
    }
}

/// <summary>The words of an <see cref="TriggerDef.ObjectEnters"/> after "When" or "Whenever".</summary>
internal static class ObjectEntersWords
{
    internal const string UnderYou = " under your control";
    internal const string UnderOpponent = " under an opponent's control";

    internal static bool BaseSizedCreatures(ObjectFilter filter) =>
        filter is ObjectFilter.And(ObjectFilter.HasCardType { Type: Majik.Core.Cards.Types.CardType.Creature }, ObjectFilter.BaseSize);

    /// <summary>"a land you control enters", "this creature or another Dragon you control enters", "one or more creatures you
    /// control enter"; null when the record is not words a line can say.</summary>
    internal static string? Of(TriggerDef.ObjectEnters trigger)
    {
        var under = !trigger.Under ? ""
            : trigger.Whose switch { TriggerPlayer.You => UnderYou, TriggerPlayer.AnOpponent => UnderOpponent, _ => null };
        if (under is null) return null;
        var other = trigger.OneOrMore && trigger.Another && BaseSizedCreatures(trigger.What);
        var noun = PermanentPhrase.Print(new PermanentPhrase(trigger.What, trigger.Whose, trigger.Another && !other),
            trigger.OneOrMore, controller: !trigger.Under, either: true);
        if (noun is null) return null;
        if (trigger.OneOrMore)
            return trigger.OrSelf || trigger.PrintedReference is not null ? null
                : $"one or more {(other ? ObjectEntersTriggerFamily.Other : "")}{noun} enter{under}";
        if (trigger.OrSelf)
        {
            if (!trigger.Another || trigger.PrintedReference is null) return null;
            noun = $"{trigger.PrintedReference} or {noun}";
        }
        else if (trigger.PrintedReference is not null) return null;

        return $"{noun} enters{under}";
    }
}
