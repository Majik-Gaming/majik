using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The one instruction shared by spell and chapter frames (CR 101.4, 701.21a).</summary>
public sealed class OpponentsSacrificeNontokenEffectFamily : INodeFamily<EffectDef.OpponentsSacrifice>
{
    internal const string Prefix = "each opponent sacrifices a nontoken ";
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
        var words = text.AsSpan(Prefix.Length, text.Length - Prefix.Length - Suffix.Length);
        foreach (var (noun, what) in Nouns)
            if (words.SequenceEqual(noun)) return new(what);
        return null;
    }

    /// <summary>"a nontoken creature"; null for a filter these words do not print.</summary>
    internal static string? Noun(ObjectFilter what)
    {
        foreach (var (noun, filter) in Nouns)
            if (filter == what) return "a nontoken " + noun;
        return null;
    }

    public string Render(EffectDef.OpponentsSacrifice node, IRenderer renderer) => Noun(node.What) is { } noun
        ? $"each opponent sacrifices {noun}{Suffix}" : throw new InvalidOperationException($"{Id} does not write {node}.");
}
