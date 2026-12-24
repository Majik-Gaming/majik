using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever you cast or copy [a kind of] spell" (CR 601.2i, 603.2, 707.10).</summary>
public sealed class SpellCastOrCopyTriggerFamily : INodeFamily<TriggerDef.SpellCastOrCopied>
{
    private const string Prefix = "Whenever you cast or copy ";
    private const string Suffix = " spell";

    public string Id => "trigger.spell-cast-or-copy";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.SpellCastOrCopied);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 601.2i", "CR 603.2", "CR 603.3a", "CR 707.10");

    public TriggerDef.SpellCastOrCopied? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text.Length <= Prefix.Length + Suffix.Length || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || !text.EndsWith(Suffix, StringComparison.Ordinal))
            return null;
        var subject = text[Prefix.Length..^Suffix.Length];
        var space = subject.IndexOf(' ');
        if (space < 0) return null;
        var words = subject[(space + 1)..];
        return SpellCastTriggerFamily.ReadKind(words) is { } filter && subject[..space] == LineText.Article(words)
            && SpellCastTriggerFamily.PrintKind(filter) == words
                ? new(filter)
                : null;
    }

    public string Render(TriggerDef.SpellCastOrCopied node, IRenderer renderer) => $"Whenever {WordsOf(node)}";

    internal static string WordsOf(TriggerDef.SpellCastOrCopied node)
    {
        var words = SpellCastTriggerFamily.PrintKind(node.Spell);
        return $"you cast or copy {LineText.Article(words)} {words}{Suffix}";
    }
}
