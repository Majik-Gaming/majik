using Majik.Core.Definitions;
using Join = Majik.Core.Definitions.EffectDef.TokenClauseJoin;

namespace Majik.Core.CardText.Families;

/// <summary>One "create" with a list of token clauses (CR 701.7a). Each clause is read by its single-kind reader.</summary>
public sealed class TokensTogetherEffectFamily : INodeFamily<EffectDef.CreateTokensTogether>
{
    private const string Create = "create ";
    private const string And = " and ";
    private const string Comma = ", ";
    private const string CommaAnd = ", and ";

    public string Id => "effect.create-tokens-together";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.CreateTokensTogether);
    public FamilyInfo Info { get; } = new()
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360776295",
        Rules = ["CR 608.2h", "CR 614.5", "CR 701.7a"],
        Form = ProofForm.PerCardGames,
    };

    internal static bool Candidate(string text)
    {
        if (!text.StartsWith(Create, StringComparison.OrdinalIgnoreCase)) return false;
        var first = text.AsSpan().IndexOf(" token", StringComparison.Ordinal);
        return first >= 0 && text.AsSpan(first + " token".Length).Contains(" token", StringComparison.Ordinal);
    }

    public EffectDef.CreateTokensTogether? Read(Phrase phrase, IGrammar grammar)
    {
        if (!Candidate(phrase.Text)) return null;
        var body = phrase.Text[Create.Length..];
        var cuts = Cuts(body);
        var parts = new List<EffectDef>();
        var joins = new List<Join>();
        EffectDef.CreateTokensTogether? found = null;

        EffectDef? ReadPart(int from, int to)
        {
            var words = phrase with { Text = Create + body[from..to], IsTokenListItem = true };
            var part = (EffectDef?)grammar.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, words)
                ?? grammar.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, words);
            return part is not null && EffectDef.CreateTokensTogether.Supports(part) ? part : null;
        }

        void ReadFrom(int start, int nextCut)
        {
            if (parts.Count > 0 && ReadPart(start, body.Length) is { } last)
            {
                if (found is not null) throw new Grammar.ConflictException(phrase.Text, [Id, Id]);
                found = new(Seq.Of<EffectDef>([.. parts, last]), Seq.Of<Join>([.. joins]));
            }
            for (var index = nextCut; index < cuts.Count; index++)
            {
                var (end, join) = cuts[index];
                if (end < start || ReadPart(start, end) is not { } part) continue;
                parts.Add(part);
                joins.Add(join);
                ReadFrom(end + Separator(join).Length, index + 1);
                parts.RemoveAt(parts.Count - 1);
                joins.RemoveAt(joins.Count - 1);
            }
        }

        ReadFrom(0, 0);
        return found;
    }

    private static List<(int Offset, Join Join)> Cuts(string body)
    {
        var cuts = new List<(int, Join)>();
        var quoted = false;
        for (var i = 0; i < body.Length; i++)
        {
            if (body[i] == '"') quoted = !quoted;
            if (quoted) continue;
            var rest = body.AsSpan(i);
            Join join;
            if (rest.StartsWith(CommaAnd, StringComparison.Ordinal)) join = Join.CommaAnd;
            else if (rest.StartsWith(And, StringComparison.Ordinal)) join = Join.And;
            else if (rest.StartsWith(Comma, StringComparison.Ordinal)) join = Join.Comma;
            else continue;
            cuts.Add((i, join));
            i += Separator(join).Length - 1;
        }
        return cuts;
    }

    private static string Separator(Join join) => join switch
    {
        Join.And => And,
        Join.Comma => Comma,
        Join.CommaAnd => CommaAnd,
        _ => throw new ArgumentOutOfRangeException(nameof(join)),
    };

    public string Render(EffectDef.CreateTokensTogether node, IRenderer renderer)
    {
        var text = new System.Text.StringBuilder(Create);
        for (var i = 0; i < node.Parts.Count; i++)
        {
            var words = renderer.Render(NodeKind.Effect, node.Parts[i]);
            if (!words.StartsWith(Create, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"A token clause must start with '{Create}'.");
            if (i > 0) text.Append(Separator(node.Joins[i - 1]));
            text.Append(words.AsSpan(Create.Length));
        }
        return text.ToString();
    }
}
