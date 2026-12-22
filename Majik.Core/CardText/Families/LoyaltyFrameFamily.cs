using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The loyalty frame, "+N: [effect].", "−N: [effect]." and "0: [effect]." (CR 606.1, 606.4), on a planeswalker card. The
/// effect is any the grammar reads and the targets are those it names (CR 602.2b). The printed minus sign (U+2212) is the
/// one read and written. A variable cost ("−X") is not read: its X is announced as the ability is activated, and no
/// frame carries it to the effect. A loyalty line on a card that is not a planeswalker is not read either. This frame
/// claims no line; <see cref="LoyaltyLineFamily"/> claims the lines it has games for.
/// </summary>
public sealed partial class LoyaltyFrameFamily : INodeFamily<LoyaltyAbilityDef>
{
    [GeneratedRegex(@"\A(?<cost>\+[1-9][0-9]*|−[1-9][0-9]*|0): (?<effect>[^:]+)\.\z", RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    public string Id => "frame.loyalty";

    public NodeKind Kind => NodeKind.Ability;

    public Type NodeType => typeof(LoyaltyAbilityDef);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 602.2b", "CR 606.1", "CR 606.3", "CR 606.4", "CR 606.6"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350773634",
        // The enclosing whole-line family's games prove the frame with its effect.
        Form = ProofForm.PerCardGames,
    };

    public LoyaltyAbilityDef? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m
            || phrase.Card is null || !LineText.IsA(phrase.Card, CardType.Planeswalker.ToString())
            || ChangeOf(m.Groups["cost"].Value) is not { } change) return null;
        var words = m.Groups["effect"].Value;
        var effect = ReadEffect(grammar, phrase with { Text = words }) ?? ReadManaThenUncounterable(grammar, phrase, words);
        return effect is null ? null : new LoyaltyAbilityDef(change, new Seq<TargetSpec>(grammar.Targets), effect);
    }

    public string Render(LoyaltyAbilityDef node, IRenderer renderer)
    {
        renderer.UseTargets([.. node.Targets]);
        return $"{CostText(node.Change)}: {RenderEffect(renderer, node.Effect)}.";
    }

    // An effect node that reads only the words after a comma or a colon starts with a small letter.
    internal static EffectDef? ReadEffect(IGrammar grammar, Phrase phrase) =>
        grammar.Read<EffectDef>(NodeKind.Effect, phrase)
        ?? grammar.Read<EffectDef>(NodeKind.Effect, phrase with { Text = SliceInfo.Lower(phrase.Text) });

    /// <summary>"Add {R} or {G}. Creature spells you cast this turn can't be countered", one instruction after the
    /// other (CR 608.2c). Only these two sentences: any two would guess at words such as "it" in the second.</summary>
    internal static EffectDef? ReadManaThenUncounterable(IGrammar grammar, Phrase phrase, string words)
    {
        var split = words.IndexOf(". ", StringComparison.Ordinal);
        return split > 0
            && ReadEffect(grammar, phrase with { Text = words[..split] }) is EffectDef.AddManaOfChosenColor mana
            && ReadEffect(grammar, phrase with { Text = words[(split + 2)..] })
                is EffectDef.SpellsYouCastCannotBeCounteredThisTurn uncounterable
            ? new EffectDef.Sequence(Seq.Of<EffectDef>(mana, uncounterable))
            : null;
    }

    /// <summary>The effect as the line prints it, less the closing full stop.</summary>
    internal static string RenderEffect(IRenderer renderer, EffectDef effect) =>
        effect is EffectDef.Sequence
        {
            Steps: [EffectDef.AddManaOfChosenColor mana, EffectDef.SpellsYouCastCannotBeCounteredThisTurn uncounterable],
        }
            ? $"{RenderEffect(renderer, mana)}. {RenderEffect(renderer, uncounterable)}"
            : SliceInfo.Sentence(renderer.Render(NodeKind.Effect, effect));

    private static int? ChangeOf(string cost)
    {
        if (cost == "0") return 0;
        return int.TryParse(cost.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? cost[0] == '+' ? n : -n
            : null;
    }

    private static string CostText(int change) => change switch
    {
        > 0 => "+" + change.ToString(CultureInfo.InvariantCulture),
        < 0 => "−" + (-change).ToString(CultureInfo.InvariantCulture),
        _ => "0",
    };
}
