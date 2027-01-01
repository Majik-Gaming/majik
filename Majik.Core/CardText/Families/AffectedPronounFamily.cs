using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"It" in the effect of a triggered ability (CR 603.2, 608.2h): the source when the ability triggers on its own
/// source, the other permanent when the event is about one, as <see cref="Phrase.Referent"/> says. Once the sentence has
/// named a target, "it" means that target, and no record says so yet, so the pronoun is not read.</summary>
public sealed class AffectedPronounFamily : INodeFamily<Affected>
{
    private const string It = "it";

    public string Id => "affected.pronoun";

    public NodeKind Kind => NodeKind.Filter;

    public Type NodeType => typeof(Affected);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 400.7", "CR 603.2", "CR 608.2h");

    public Affected? Read(Phrase phrase, IGrammar grammar)
    {
        if (grammar.Targets.Count > 0) return null;
        if (phrase is { Text: "her", Referent: Referent.Source }) return new Affected.ThisObject(phrase.Text);
        if (phrase.Text != It) return null;
        return phrase.Referent switch
        {
            Referent.Source => new Affected.ThisObject(It),
            Referent.TriggeringPermanent => new Affected.TriggeringPermanent(),
            _ => null,
        };
    }

    public string Render(Affected node, IRenderer renderer) => node is Affected.TriggeringPermanent
        ? It
        : throw new InvalidOperationException($"{Id} does not write {node}.");
}
