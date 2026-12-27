using Majik.Core.Definitions;
using NounKind = Majik.Core.Definitions.EffectDef.NontokenSacrificeKind;

namespace Majik.Core.CardText.Families;

/// <summary>The one instruction shared by spell and chapter frames (CR 101.4, 701.21a).</summary>
public sealed class OpponentsSacrificeNontokenEffectFamily : INodeFamily<EffectDef.OpponentsSacrificeNontoken>
{
    internal const string Prefix = "each opponent sacrifices a nontoken ";
    private const string Suffix = " of their choice";

    private static readonly (NounKind Kind, string Noun)[] Nouns =
    [
        (NounKind.Permanent, "permanent"),
        (NounKind.Creature, "creature"),
        (NounKind.Artifact, "artifact"),
        (NounKind.Enchantment, "enchantment"),
        (NounKind.ArtifactOrEnchantment, "artifact or enchantment"),
        (NounKind.CreatureOrPlaneswalker, "creature or planeswalker"),
    ];

    public string Id => "effect.opponents-sacrifice-nontoken";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.OpponentsSacrificeNontoken);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 101.4", "CR 110.2", "CR 111.1", "CR 701.21a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985826",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.OpponentsSacrificeNontoken? Read(Phrase phrase, IGrammar grammar) => ReadWords(phrase.Text);

    internal static EffectDef.OpponentsSacrificeNontoken? ReadWords(string text)
    {
        if (text.Length <= Prefix.Length + Suffix.Length || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || !text.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        var words = text.AsSpan(Prefix.Length, text.Length - Prefix.Length - Suffix.Length);
        foreach (var (kind, noun) in Nouns)
            if (words.SequenceEqual(noun)) return new(kind);
        return null;
    }

    internal static string Noun(NounKind kind) => Nouns.First(entry => entry.Kind == kind).Noun;

    public string Render(EffectDef.OpponentsSacrificeNontoken node, IRenderer renderer) => Prefix + Noun(node.Kind) + Suffix;
}
