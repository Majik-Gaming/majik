using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent you control or the source itself becomes a target (CR 115.7, 603.2c, 707.10c).</summary>
public sealed class BecomesTargetTriggerFamily : INodeFamily<TriggerDef.BecomesTarget>
{
    private const string Prefix = "Whenever ";
    private const string Verb = " becomes the target of a spell";
    private const string Ability = " or ability";
    private const string Opponent = " an opponent controls";
    private const string You = " you control";
    private const string First = " for the first time each turn";
    private const string Suffix = Verb + Ability + Opponent;
    private static readonly ObjectFilter Dragon = ObjectFilter.Is(CardSubtype.Dragon);

    public string Id => "trigger.becomes-target";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.BecomesTarget);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 115.7", "CR 603.2c", "CR 603.3a");

    public TriggerDef.BecomesTarget? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var cut = text.IndexOf(Verb, Prefix.Length, StringComparison.Ordinal);
        if (cut <= Prefix.Length) return null;
        var subject = text[Prefix.Length..cut];
        if (SelfReference.IsWholeReference(subject, phrase.Card))
            return text[cut..] switch
            {
                Verb + Ability + You + First => new(ObjectFilter.Any, subject, TriggerPlayer.You, FirstEachTurn: true),
                Verb + Ability + First => new(ObjectFilter.Any, subject, TriggerPlayer.APlayer, FirstEachTurn: true),
                Verb + Opponent => new(ObjectFilter.Any, subject, SpellOnly: true),
                _ => null,
            };
        return text.AsSpan(cut).SequenceEqual(Suffix) && PermanentPhrase.Read(subject, phrase.Card) is
            { Whose: TriggerPlayer.You, Another: false } controlled && controlled.What == Dragon
            ? new(controlled.What) : null;
    }

    public string Render(TriggerDef.BecomesTarget node, IRenderer renderer) => Prefix + WordsOf(node);

    internal static string WordsOf(TriggerDef.BecomesTarget node)
    {
        if (node.PrintedReference is not { } self)
            return (PermanentPhrase.Print(new(node.What, TriggerPlayer.You, Another: false))
                ?? throw new InvalidOperationException("The permanent has no printed targeting phrase.")) + Suffix;
        return self + Verb + (node.SpellOnly ? "" : Ability) + (node.Who switch
        {
            TriggerPlayer.You => You,
            TriggerPlayer.AnOpponent => Opponent,
            _ => "",
        }) + (node.FirstEachTurn ? First : "");
    }
}
