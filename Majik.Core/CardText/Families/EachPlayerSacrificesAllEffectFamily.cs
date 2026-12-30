using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Each player sacrifices all [permanents] they control [that are one or more colors]" (CR 101.4, 105.2,
/// 701.21a): one event for all players. A card with no color, a devoid card among them, is not one of "one or more
/// colors" (CR 105.2c, 702.114a).</summary>
public sealed class EachPlayerSacrificesAllEffectFamily : INodeFamily<EffectDef.EachPlayerSacrificesAll>
{
    internal const string Prefix = "each player sacrifices all ";
    private const string TheyControl = " they control";
    private const string Colored = " that are one or more colors";

    private static readonly (string Noun, ObjectFilter What)[] Nouns =
    [
        ("permanents", ObjectFilter.Any),
        ("creatures", ObjectFilter.Is(CardType.Creature)),
        ("artifacts", ObjectFilter.Is(CardType.Artifact)),
        ("enchantments", ObjectFilter.Is(CardType.Enchantment)),
        ("lands", ObjectFilter.Is(CardType.Land)),
        ("planeswalkers", ObjectFilter.Is(CardType.Planeswalker)),
        ("battles", ObjectFilter.Is(CardType.Battle)),
    ];

    private static readonly ObjectFilter OneOrMoreColors = !TargetPhraseFamily.Colorless;

    public string Id => "effect.each-player-sacrifices-all";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.EachPlayerSacrificesAll);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 101.4", "CR 105.2", "CR 105.2c", "CR 608.2h", "CR 701.21a", "CR 702.12b"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985826",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.EachPlayerSacrificesAll? Read(Phrase phrase, IGrammar grammar) => ReadWords(phrase.Text);

    internal static EffectDef.EachPlayerSacrificesAll? ReadWords(string text)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        foreach (var (noun, what) in Nouns)
        {
            var words = text.AsSpan(Prefix.Length);
            if (!words.StartsWith(noun) || !words[noun.Length..].StartsWith(TheyControl)) continue;
            var rest = words[(noun.Length + TheyControl.Length)..];
            if (rest.Length == 0) return new(what);
            return rest.SequenceEqual(Colored) ? new(what == ObjectFilter.Any ? OneOrMoreColors : what & OneOrMoreColors) : null;
        }

        return null;
    }

    /// <summary>The words after "sacrifices"; null for a filter these words do not print.</summary>
    internal static string? Words(ObjectFilter what)
    {
        foreach (var (noun, filter) in Nouns)
        {
            if (what == filter) return $"all {noun}{TheyControl}";
            if (what == (filter == ObjectFilter.Any ? OneOrMoreColors : filter & OneOrMoreColors)) return $"all {noun}{TheyControl}{Colored}";
        }

        return null;
    }

    public string Render(EffectDef.EachPlayerSacrificesAll node, IRenderer renderer) => Words(node.What) is { } words
        ? $"each player sacrifices {words}" : throw new InvalidOperationException($"{Id} does not write {node}.");
}
