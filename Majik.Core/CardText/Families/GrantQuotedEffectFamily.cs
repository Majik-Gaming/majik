using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "target creature gains "…" until end of turn", "Until end of turn, lands you control gain "…"": the permanents the words
/// pick gain the quoted ability (CR 113.2c, 611.2c, 613.1f, 514.2). The same sentence with a change of size or keywords in
/// front of the quote is a sequence, read by <see cref="PumpAndGrantEffectFamily"/>; both readings are
/// <see cref="QuotedTurnChange"/>'s.
/// </summary>
public sealed class GrantQuotedEffectFamily : INodeFamily<EffectDef.GrantQuotedThisTurn>
{
    public string Id => "effect.grant-quoted";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.GrantQuotedThisTurn);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 113.2c", "CR 113.8", "CR 514.2", "CR 611.2c", "CR 613.1f"],
        Item = QuotedTurnChange.Item,
        Form = ProofForm.PerCardGames,
    };

    EffectDef.GrantQuotedThisTurn? INodeFamily<EffectDef.GrantQuotedThisTurn>.Read(Phrase phrase, IGrammar grammar) =>
        QuotedTurnChange.Read(phrase, grammar, joined: false) as EffectDef.GrantQuotedThisTurn;

    string INodeFamily<EffectDef.GrantQuotedThisTurn>.Render(EffectDef.GrantQuotedThisTurn node, IRenderer renderer) =>
        QuotedTurnChange.Render(null, [], node, renderer);
}

/// <summary>
/// The sentence that gives a quoted ability for a turn: "[subject] [gets +N/+N and] gain(s) [keywords and] "quote"", with
/// "until end of turn" in front or behind. The words before the quote are read by the readers of the same change without
/// one, the quote by <see cref="QuotedAbility.ReadGiven"/>.
/// </summary>
internal static class QuotedTurnChange
{
    internal const string Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360590847";

    private const string Lasts = " until end of turn";
    private const string Leading = "until end of turn, ";

    // Both families are asked every sentence, and reading a quote is dear: each turns the other's shape away first.
    // joined: something stands before the quote's own "gain", a change of size or a list of keywords.
    internal static EffectDef? Read(Phrase phrase, IGrammar grammar, bool joined)
    {
        // Every effect of the pool is asked: a sentence without a quotation mark costs one search.
        var text = phrase.Text;
        if (text.IndexOf('"', StringComparison.Ordinal) < 0 || !text.Contains(" gain", StringComparison.Ordinal)) return null;
        var first = text.StartsWith(Leading, StringComparison.OrdinalIgnoreCase);
        if (first) text = text[Leading.Length..];
        var open = text.IndexOf('"', StringComparison.Ordinal);
        var close = text.LastIndexOf('"');
        if (open < 1 || close <= open + 1 || text.AsSpan(close + 1) is var after && !after.SequenceEqual(first ? "" : Lasts))
            return null;
        var quote = text[(open + 1)..close];
        // The quoted sentence's period closes the outer sentence where the duration leads; before a trailing duration it
        // is not printed.
        if (quote.Contains('"', StringComparison.Ordinal) || (!first && quote.EndsWith('.'))) return null;
        if (!first) quote += ".";
        var head = text[..open];
        var verb = Verb(head);
        if (joined != (verb is null || head.AsSpan(0, head.Length - verb.Length - 2).EndsWith(" and"))) return null;

        EffectDef? before;
        Affected who;
        if (verb is { } bare)
        {
            var subject = head[..^(bare.Length + 2)];
            if (subject.EndsWith(" and", StringComparison.Ordinal))
            {
                before = Change<EffectDef.ModifyPt>(grammar, phrase, subject[..^" and".Length]);
                if (before is not EffectDef.ModifyPt pump || bare != EffectPhrases.Verb(pump.Who, "gain")) return null;
                who = pump.Who;
            }
            else
            {
                if (EffectPhrases.Subject(grammar, phrase, subject) is not { } named || !EffectPhrases.Agrees(named, bare, "gain"))
                    return null;
                (before, who) = (null, named);
            }
        }
        else
        {
            if (!head.EndsWith(" and ", StringComparison.Ordinal) || Unlist(head[..^" and ".Length]) is not { } body) return null;
            before = body.Contains(" get", StringComparison.Ordinal)
                ? Change<EffectDef.Sequence>(grammar, phrase, body) : Change<EffectDef.GrantKeywords>(grammar, phrase, body);
            var grant = before switch
            {
                EffectDef.GrantKeywords only => only,
                EffectDef.Sequence { Steps: [EffectDef.ModifyPt, EffectDef.GrantKeywords both] } => both,
                _ => null,
            };
            if (grant is null) return null;
            who = grant.Who;
        }

        if (Bearer(who, quote, phrase, grammar) is not { } bearer || QuotedAbility.ReadGiven(quote, bearer) is not { } ability)
            return null;
        var given = new EffectDef.GrantQuotedThisTurn(ability, who) { DurationFirst = first };
        if (before is null) return given;
        IEnumerable<EffectDef> steps = before is EffectDef.Sequence sequence ? sequence.Steps.AsEnumerable() : [before];
        return new EffectDef.Sequence(Seq.Of<EffectDef>([.. steps.Select(step => Placed(step, first)), given]));
    }

    private static EffectDef Placed(EffectDef step, bool first) =>
        first && step is IPrintsDurationFirst part ? part.Printing(true) : step;

    private static string? Verb(string head) =>
        head.EndsWith(" gains ", StringComparison.Ordinal) ? "gains"
        : head.EndsWith(" gain ", StringComparison.Ordinal) ? "gain" : null;

    private static T? Change<T>(IGrammar grammar, Phrase phrase, string words) where T : EffectDef, IEquatable<T> =>
        grammar.Read<T>(NodeKind.Effect, phrase with { Text = words + Lasts });

    // The quote is the last item of the list: "trample and "…"", "trample, wither, and "…"". What stands before the
    // last join is listed again without it, and a comma where a list of one has none is refused.
    private static string? Unlist(string body)
    {
        var at = Math.Max(body.LastIndexOf(" gains ", StringComparison.Ordinal), body.LastIndexOf(" gain ", StringComparison.Ordinal));
        if (at < 0) return null;
        var list = body.IndexOf(' ', at + 1) + 1;
        var comma = body.EndsWith(',');
        var words = (comma ? body[..^1] : body)[list..].Split(", ");
        return comma != words.Length > 1 ? null : body[..list] + Join(words);
    }

    private static string Join(IReadOnlyList<string> items) => items.Count switch
    {
        1 => items[0],
        2 => $"{items[0]} and {items[1]}",
        _ => $"{string.Join(", ", items.Take(items.Count - 1))}, and {items[^1]}",
    };

    // CR 201.5: what the quote calls its bearer says what it is read against; otherwise the subject's own types.
    private static CardEntity? Bearer(Affected who, string quote, Phrase phrase, IGrammar grammar)
    {
        var named = quote.Contains("his creature", StringComparison.Ordinal) ? "Creature"
            : quote.Contains("his land", StringComparison.Ordinal) ? "Land"
            : quote.Contains("his permanent", StringComparison.Ordinal) ? "Permanent" : null;
        ObjectFilter? filter = who switch
        {
            Affected.Each { Filter: ZoneSelector group } => group.Filter,
            Affected.Target target when grammar is IRenderer read && read.Target(target.Slot).Filter is ZoneSelector aimed =>
                aimed.Filter,
            _ => null,
        };
        if (who is Affected.ThisObject) return phrase.Card;
        if (filter is null) return null;
        return named is null ? StaticGrantFamily.Bearer(filter) : new CardEntity { Name = "", TypeLine = named };
    }

    internal static string Render(EffectDef.ModifyPt? pump, IReadOnlyList<AbilityDef.Keyword> keywords,
        EffectDef.GrantQuotedThisTurn given, IRenderer renderer)
    {
        var who = given.Who;
        var subject = renderer.Render(NodeKind.Filter, who);
        var head = pump is null ? $"{subject} {EffectPhrases.Verb(who, "gain")}"
            : $"{subject} {EffectPhrases.Verb(who, "get")} {EffectPhrases.Pair(renderer, pump.Power, pump.Toughness)} and "
              + EffectPhrases.Verb(who, "gain");
        var bearer = who switch
        {
            Affected.Each { Filter: ZoneSelector group } => StaticGrantFamily.Bearer(group.Filter),
            Affected.Target target when renderer.Target(target.Slot).Filter is ZoneSelector aimed => StaticGrantFamily.Bearer(aimed.Filter),
            _ => new CardEntity { Name = "", TypeLine = "Creature" },
        };
        var quote = QuotedAbility.PrintGiven(given.Ability, bearer)
            ?? throw new InvalidOperationException("The quoted ability has no printed form.");
        if (!given.DurationFirst) quote = quote.TrimEnd('.');
        var items = keywords.Select(k => renderer.Render(NodeKind.Keyword, k)).Append($"\"{quote}\"").ToList();
        return head + " " + Join(items) + Lasts;
    }
}
