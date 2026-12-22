using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Whenever [this creature or] [a|an|another] [permanent] [you control] dies" (CR 700.4, 603.10a). The permanent is read by
/// <see cref="PermanentPhrase"/>, with the words a departing permanent is asked (its counters and toughness); this family reads
/// only the source named beside it and "dies". "One or more", "is put into a graveyard" and "leaves the battlefield" are not
/// read.
/// </summary>
public sealed class ObjectLeavesTriggerFamily : INodeFamily<TriggerDef.ObjectLeaves>
{
    private const string Whenever = "Whenever ";
    private const string OrAnother = " or another ";

    public string Id => "trigger.object-leaves";

    public NodeKind Kind => NodeKind.Trigger;

    public Type NodeType => typeof(TriggerDef.ObjectLeaves);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.1", "CR 603.2", "CR 603.6c", "CR 603.10a", "CR 700.4",
        "CR 109.5", "CR 102.3", "CR 201.5");

    public TriggerDef.ObjectLeaves? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Whenever, StringComparison.Ordinal) || !text.EndsWith(ObjectLeavesWords.Dies, StringComparison.Ordinal)
            || text.Length <= Whenever.Length + ObjectLeavesWords.Dies.Length) return null;
        var subject = text[Whenever.Length..^ObjectLeavesWords.Dies.Length];

        string? self = null;
        if (subject.IndexOf(OrAnother, StringComparison.Ordinal) is var join and > 0)
        {
            self = subject[..join];
            if (self == WholeLineFamily.OwnName || !SelfReference.IsWholeReference(self, phrase.Card)) return null;
            subject = subject[(join + " or ".Length)..];
        }

        if (PermanentPhrase.Read(subject, phrase.Card, departure: true) is not { } read) return null;
        if (self is not null && !read.Another) return null;
        return new TriggerDef.ObjectLeaves(read.Whose, read.What, DepartureEvent.Dies, read.Another, OrSelf: self is not null,
            PrintedReference: self);
    }

    public string Render(TriggerDef.ObjectLeaves node, IRenderer renderer) =>
        Whenever + (ObjectLeavesWords.Of(node) ?? throw new InvalidOperationException($"{Id} does not write {node}."));
}

/// <summary>The words of an <see cref="TriggerDef.ObjectLeaves"/> after "Whenever".</summary>
internal static class ObjectLeavesWords
{
    internal const string Dies = " dies";

    /// <summary>"a creature you control dies", "this creature or another creature dies"; null when the record is not words a
    /// line can say.</summary>
    internal static string? Of(TriggerDef.ObjectLeaves trigger)
    {
        if (trigger.To != DepartureEvent.Dies || trigger.OneOrMore) return null;
        var noun = PermanentPhrase.Print(new PermanentPhrase(trigger.What, trigger.Whose, trigger.Another), departure: true);
        if (noun is null) return null;
        if (trigger.OrSelf)
        {
            if (!trigger.Another || trigger.PrintedReference is null) return null;
            noun = $"{trigger.PrintedReference} or {noun}";
        }
        else if (trigger.PrintedReference is not null) return null;

        return noun + Dies;
    }
}
