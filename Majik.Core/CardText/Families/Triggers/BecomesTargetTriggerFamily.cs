using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent you control or the source itself becomes a target (CR 115.7, 603.2c, 707.10c).</summary>
public sealed class BecomesTargetTriggerFamily : INodeFamily<TriggerDef.BecomesTarget>
{
    private const string Prefix = "Whenever ";
    private const string When = "When ";
    private const string Verb = " becomes the target of a spell";
    private const string Ability = " or ability";
    private const string Opponent = " an opponent controls";
    private const string You = " you control";
    private const string First = " for the first time each turn";
    private const string EnchantedCreature = "enchanted creature";
    private const string Suffix = Verb + Ability + Opponent;
    private static readonly ObjectFilter Dragon = ObjectFilter.Is(CardSubtype.Dragon);

    public string Id => "trigger.becomes-target";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.BecomesTarget);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 115.7", "CR 603.2c", "CR 603.3a");

    public TriggerDef.BecomesTarget? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        var prefix = text.StartsWith(Prefix, StringComparison.Ordinal) ? Prefix
            : text.StartsWith(When, StringComparison.Ordinal) ? When : null;
        if (prefix is null) return null;
        var cut = text.IndexOf(Verb, prefix.Length, StringComparison.Ordinal);
        if (cut <= prefix.Length) return null;
        var subject = text[prefix.Length..cut];
        if (prefix == When && subject == EnchantedCreature
            && text[cut..] is Verb or Verb + Ability)
            return new(ObjectFilter.Any, Who: TriggerPlayer.APlayer, SpellOnly: text.AsSpan(cut).SequenceEqual(Verb))
                { SaysWhen = true, EnchantedCreature = true };
        if (SelfReference.IsWholeReference(subject, phrase.Card))
        {
            if (prefix == When)
                return text[cut..] switch
                {
                    Verb => new(ObjectFilter.Any, subject, TriggerPlayer.APlayer, SpellOnly: true) { SaysWhen = true },
                    Verb + Ability => new(ObjectFilter.Any, subject, TriggerPlayer.APlayer) { SaysWhen = true },
                    _ => null,
                };
            return text[cut..] switch
            {
                Verb + Ability + You + First => new(ObjectFilter.Any, subject, TriggerPlayer.You, FirstEachTurn: true),
                Verb + Ability + First => new(ObjectFilter.Any, subject, TriggerPlayer.APlayer, FirstEachTurn: true),
                Verb + Opponent => new(ObjectFilter.Any, subject, SpellOnly: true),
                _ => null,
            };
        }
        return prefix == Prefix && text.AsSpan(cut).SequenceEqual(Suffix) && PermanentPhrase.Read(subject, phrase.Card) is
            { Whose: TriggerPlayer.You, Another: false } controlled && controlled.What == Dragon
            ? new(controlled.What) : null;
    }

    public string Render(TriggerDef.BecomesTarget node, IRenderer renderer) =>
        (node.SaysWhen ? When : Prefix) + WordsOf(node);

    internal static string WordsOf(TriggerDef.BecomesTarget node)
    {
        if (node.EnchantedCreature) return EnchantedCreature + Verb + (node.SpellOnly ? "" : Ability);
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
