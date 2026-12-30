using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When [this permanent] enters and whenever [an event]" (CR 603.2, 603.6a). The event after "whenever" is
/// read by its own family.</summary>
public sealed class EntersOrWatchedTriggerFamily : INodeFamily<TriggerDef.EntersOrWatched>
{
    private const string When = "When ";
    private const string Joint = " enters and whenever ";

    internal static IEnumerable<TriggerDef.EntersOrWatched> Events() =>
        PlayerDrawsTriggerFamily.Events()
            .Append<TriggerDef>(new TriggerDef.SpellCast(TriggerPlayer.You, null)
            {
                ManaValue = new TriggerDef.SpellCast.ManaValueTest.AtLeast(5),
            })
            .Select(watched => new TriggerDef.EntersOrWatched(watched, "this creature"));

    public string Id => "trigger.enters-or-watched";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.EntersOrWatched);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.1", "CR 603.2", "CR 603.6a");

    public TriggerDef.EntersOrWatched? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(When, StringComparison.Ordinal)) return null;
        var at = text.IndexOf(Joint, StringComparison.Ordinal);
        if (at <= When.Length) return null;
        var self = text[When.Length..at];
        if (self == WholeLineFamily.OwnName || !SelfReference.IsWholeReference(self, phrase.Card)) return null;
        var watched = grammar.Read<TriggerDef>(NodeKind.Trigger, new Phrase("Whenever " + text[(at + Joint.Length)..], phrase.Card));
        return watched is TriggerDef.PlayerDraws or TriggerDef.SpellCast { Who: TriggerPlayer.You }
            ? new TriggerDef.EntersOrWatched(watched, self) : null;
    }

    public string Render(TriggerDef.EntersOrWatched node, IRenderer renderer) =>
        When + (node.PrintedReference ?? "this creature") + Joint + node.Watched.Words;
}
