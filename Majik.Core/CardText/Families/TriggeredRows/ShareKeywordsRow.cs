using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Share battlefield keywords at resolution (CR 608.2h, 611.2c).</summary>
internal sealed class ShareKeywordsRow : TriggerInstructionRow
{
    private const string Group = "creatures you control gain ";
    private const string Self = "this creature gains ";
    private const string It = "it gains ";
    private const string Until = " until end of turn if ";
    private const string Continuation = ". The same is true for ";

    internal override string Id => "share-keywords";
    internal override bool Records(EffectDef effect) => effect is EffectDef.ShareKeywords;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.ShareKeywords { Families.Count: >= 2 } share && share.Donors == EffectDef.ShareKeywords.CreatureTeam
        && (share.Recipients == share.Donors || share.Recipients is Affected.ThisObject { PrintedReference: "this creature" or "it" });
    internal override bool AcceptsEvent(EffectDef effect, TriggerDef trigger) =>
        ((EffectDef.ShareKeywords)effect).Recipients switch
        {
            Affected.Each => trigger is TriggerDef.EachUpkeep or TriggerDef.EachCombat,
            Affected.ThisObject { PrintedReference: "this creature" } => trigger is TriggerDef.EachCombat,
            Affected.ThisObject { PrintedReference: "it" } => trigger is TriggerDef.AttacksSelf { While: null },
            _ => false,
        };
    internal override bool Joins(EffectDef effect) => false;
    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.ShareKeywords { Recipients: Affected.ThisObject self } ? Changes(self) : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        Read(phrase.Text, phrase.Referent, out _);

    internal static string? Refusal(string text)
    {
        if (!text.Contains(Continuation, StringComparison.Ordinal)) return null;
        var cut = text.IndexOf(", ", StringComparison.Ordinal);
        if (cut < 0) return null;
        Read(text[(cut + 2)..].TrimEnd('.'), Referent.Source, out var refusal);
        return refusal;
    }

    private static EffectDef.ShareKeywords? Read(string words, Referent referent, out string? refusal)
    {
        refusal = null;
        var prefix = words.StartsWith(Group, StringComparison.Ordinal) ? Group
            : words.StartsWith(Self, StringComparison.Ordinal) ? Self
            : referent == Referent.Source && words.StartsWith(It, StringComparison.Ordinal) ? It : null;
        if (prefix is null) return null;
        var listStart = words.IndexOf(Continuation, StringComparison.Ordinal);
        var until = words.IndexOf(Until, prefix.Length, StringComparison.Ordinal);
        if (until <= prefix.Length || listStart <= until + Until.Length) return null;
        var first = words[prefix.Length..until];
        var condition = words[(until + Until.Length)..listStart];
        if (condition != Condition(prefix, first))
        {
            if (condition.Contains("graveyard", StringComparison.Ordinal))
                refusal = "Keyword sharing requires battlefield donors";
            return null;
        }

        var rest = words[(listStart + Continuation.Length)..];
        var printed = rest.Replace(", and ", ", ", StringComparison.Ordinal).Replace(" and ", ", ", StringComparison.Ordinal)
            .Split(", ", StringSplitOptions.None);
        if (rest != ListWords(printed)) return null;

        var families = new List<string>(printed.Length + 1);
        foreach (var keyword in printed.Prepend(first))
        {
            var family = keyword switch
            {
                "landwalk" => "Landwalk",
                "protection" => "Protection",
                _ => KeywordNames.TryCanonical(keyword, out var canonical) ? canonical : keyword,
            };
            if (!EffectDef.ShareKeywords.SupportedFamily(family))
            {
                refusal = $"Unsupported shared keyword '{keyword}'";
                return null;
            }
            families.Add(family);
        }

        var donors = EffectDef.ShareKeywords.CreatureTeam;
        Affected recipients = prefix == Group ? donors : new Affected.ThisObject(prefix == It ? "it" : "this creature");
        return new(donors, recipients, new Seq<string>(families));
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var share = (EffectDef.ShareKeywords)effect;
        var prefix = share.Recipients switch
        {
            Affected.ThisObject { PrintedReference: "it" } => It,
            Affected.ThisObject => Self,
            _ => Group,
        };
        var first = share.Families[0].ToLowerInvariant();
        return prefix + first + Until + Condition(prefix, first) + Continuation
            + ListWords([.. share.Families.Skip(1).Select(keyword => keyword.ToLowerInvariant())]);
    }

    private static string Condition(string prefix, string first) => prefix == Group
        ? "a creature you control has " + first : "you control a creature with " + first;

    private static string ListWords(string[] words) => words.Length switch
    {
        1 => words[0],
        2 => string.Join(" and ", words),
        _ => string.Join(", ", words[..^1]) + ", and " + words[^1],
    };
}
