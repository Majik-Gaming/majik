using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The proved wording for a permanent you control becoming the target of an opposing spell or ability.</summary>
public sealed class BecomesTargetTriggerFamily : INodeFamily<TriggerDef.BecomesTarget>
{
    private const string Prefix = "Whenever ";
    private const string Suffix = " becomes the target of a spell or ability an opponent controls";
    private static readonly ObjectFilter Dragon = ObjectFilter.Is(CardSubtype.Dragon);

    public string Id => "trigger.becomes-target";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.BecomesTarget);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 115.7", "CR 603.2c", "CR 603.3a");

    public TriggerDef.BecomesTarget? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text.Length <= Prefix.Length + Suffix.Length || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || !text.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        return PermanentPhrase.Read(text[Prefix.Length..^Suffix.Length], phrase.Card) is
            { Whose: TriggerPlayer.You, Another: false } subject && subject.What == Dragon
            ? new(subject.What) : null;
    }

    public string Render(TriggerDef.BecomesTarget node, IRenderer renderer) => Prefix + WordsOf(node);

    internal static string WordsOf(TriggerDef.BecomesTarget node) =>
        (PermanentPhrase.Print(new(node.What, TriggerPlayer.You, Another: false))
            ?? throw new InvalidOperationException("The permanent has no printed targeting phrase.")) + Suffix;
}
