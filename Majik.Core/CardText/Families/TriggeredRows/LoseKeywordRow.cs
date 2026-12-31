using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"It loses [keyword] until end of turn" after an event with one battlefield creature (CR 400.7, 613.1f).</summary>
internal sealed class LoseKeywordRow : TriggerInstructionRow
{
    internal override string Id => "lose-keyword";

    private const string Prefix = "it loses ";
    private const string Suffix = " until end of turn";

    internal override bool Records(EffectDef effect) => effect is EffectDef.LoseKeyword;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.LoseKeyword { Keyword: var keyword }
        && KeywordGrants.Has(keyword, KeywordGrants.Use.Turn);
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.BattlefieldCreature;
    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (phrase.Referent != Referent.TriggeringPermanent || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || !text.EndsWith(Suffix, StringComparison.Ordinal) || text.Length <= Prefix.Length + Suffix.Length)
            return null;
        var keyword = SliceInfo.Sentence(text[Prefix.Length..^Suffix.Length]);
        return KeywordGrants.Has(keyword, KeywordGrants.Use.Turn) ? new EffectDef.LoseKeyword(keyword) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) => effect is EffectDef.LoseKeyword { Keyword: var keyword }
        ? Prefix + keyword.ToLowerInvariant() + Suffix : null;
}
