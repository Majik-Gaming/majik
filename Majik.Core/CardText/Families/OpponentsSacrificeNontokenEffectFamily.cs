using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Each opponent sacrifices [a kind] of their choice", the one instruction shared by spell and chapter frames
/// (CR 101.4, 102.3, 701.21a). The kind is any noun the shared permanent noun reads ("an artifact", "a creature with
/// flying"), a "nontoken" kind of <see cref="Nouns"/> or "a creature token" (CR 111.1). "Another" needs the source and is
/// not read here.</summary>
public sealed class OpponentsSacrificeNontokenEffectFamily : INodeFamily<EffectDef.OpponentsSacrifice>
{
    internal const string Prefix = "each opponent sacrifices a";
    private const string Verb = "each opponent sacrifices ";
    private const string NontokenArticle = "a nontoken ";
    private const string CreatureToken = "a creature token";
    private const string AnyPermanent = "a permanent";
    private const string Suffix = " of their choice";

    // The closed set of kinds the games play. Another noun is one more row, with its game.
    private static readonly (string Noun, ObjectFilter What)[] Nouns =
    [
        ("permanent", !ObjectFilter.Token),
        ("creature", Nontoken(ObjectFilter.Is(CardType.Creature))),
        ("artifact", Nontoken(ObjectFilter.Is(CardType.Artifact))),
        ("enchantment", Nontoken(ObjectFilter.Is(CardType.Enchantment))),
        ("artifact or enchantment", Nontoken(ObjectFilter.Is(CardType.Artifact) | ObjectFilter.Is(CardType.Enchantment))),
        ("creature or planeswalker", Nontoken(ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Planeswalker))),
    ];

    private static ObjectFilter Nontoken(ObjectFilter kind) => !ObjectFilter.Token & kind;

    public string Id => "effect.opponents-sacrifice-nontoken";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.OpponentsSacrifice);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 101.4", "CR 110.2", "CR 111.1", "CR 701.21a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985826",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.OpponentsSacrifice? Read(Phrase phrase, IGrammar grammar) => ReadWords(phrase.Text);

    internal static EffectDef.OpponentsSacrifice? ReadWords(string text)
    {
        if (text.Length <= Prefix.Length + Suffix.Length || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || !text.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        var words = text[Verb.Length..^Suffix.Length];
        return KindOf(words) is { } what && Noun(what) == words ? new(what) : null;
    }

    internal static ObjectFilter? KindOf(string words)
    {
        if (words.StartsWith(NontokenArticle, StringComparison.Ordinal))
        {
            foreach (var (noun, what) in Nouns)
                if (words.AsSpan(NontokenArticle.Length).SequenceEqual(noun)) return what;
            return null;
        }

        if (words == CreatureToken) return ObjectFilter.Is(CardType.Creature) & ObjectFilter.Token;
        if (words == AnyPermanent) return ObjectFilter.Any;
        return words.StartsWith("another ", StringComparison.Ordinal) ? null : PermanentNounFamily.ReadWords(words);
    }

    /// <summary>"a nontoken creature", "a creature token", "an artifact"; null for a filter these words do not print.</summary>
    internal static string? Noun(ObjectFilter what)
    {
        foreach (var (noun, filter) in Nouns)
            if (filter == what) return NontokenArticle + noun;
        if (what == (ObjectFilter.Is(CardType.Creature) & ObjectFilter.Token)) return CreatureToken;
        if (what == ObjectFilter.Any) return AnyPermanent;
        // "a nontoken creature" is one word of the shared noun too; the table above already wrote it.
        return PermanentNounFamily.Print(what) is { } words && !words.StartsWith("another ", StringComparison.Ordinal)
            && !words.Contains("nontoken", StringComparison.Ordinal) ? words : null;
    }

    public string Render(EffectDef.OpponentsSacrifice node, IRenderer renderer) => Noun(node.What) is { } noun
        ? $"each opponent sacrifices {noun}{Suffix}" : throw new InvalidOperationException($"{Id} does not write {node}.");
}
