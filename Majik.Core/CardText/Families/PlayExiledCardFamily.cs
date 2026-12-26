using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You may play the exiled card without paying its mana cost" with or without a final "if &lt;condition&gt;" (CR 608.2g, 118.9, 305.1,
/// 607.2a, 608.2c): the effect of an ability of a permanent that exiled a card with hideaway (CR 702.75a). The condition is whatever the
/// condition families read after "if ": it is part of the effect and asked as it resolves. Not read: "the exiled cards", a card that is
/// cast but not played, a cost other than none, and an "if" the condition families do not read (the whole phrase is refused).
/// </summary>
public sealed partial class PlayExiledCardFamily : INodeFamily<EffectDef.PlayExiledCard>
{
    private const string Words = "You may play the exiled card without paying its mana cost";

    [GeneratedRegex(@"^" + Words + @"(?: if (?<condition>.+))?$")]
    private static partial Regex Printed();

    public string Id => "effect.play-exiled-card";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.PlayExiledCard);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 608.2g", "CR 118.9", "CR 305.1", "CR 305.2b", "CR 305.3", "CR 607.2a", "CR 608.2c", "CR 702.75a"],
        Item = "Majik-Gaming/majik#5662",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.PlayExiledCard? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        if (!m.Groups["condition"].Success) return new EffectDef.PlayExiledCard();
        var words = m.Groups["condition"].Value;
        var sentence = char.ToUpperInvariant(words[0]) + words[1..];
        return grammar.Read<ConditionDef>(NodeKind.Condition, phrase with { Text = sentence })
            is { AsksTheAttack: false, AsksTheEventObject: false } condition
            ? new EffectDef.PlayExiledCard(condition)
            : null;
    }

    public string Render(EffectDef.PlayExiledCard node, IRenderer renderer)
    {
        var words = node.AtMostOne ? "You may play one of them without paying its mana cost" : Words;
        if (node.If is null) return words;
        var condition = renderer.Render(NodeKind.Condition, node.If);
        return $"{words} if {char.ToLowerInvariant(condition[0])}{condition[1..]}";
    }
}
