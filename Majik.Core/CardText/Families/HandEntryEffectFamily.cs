using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You may put a (kind of card) from your hand onto the battlefield", tapped, or tapped and attacking: the whole
/// instruction, "may" included (CR 400.2, 608.2d), with its mana value bound (CR 202.3). Nothing is targeted. The noun is
/// <see cref="CostModifierFamily.ReadCardWords"/>'s. What a line says about the card after this sentence, "if you do" and
/// "this way" are read by nothing here.
/// </summary>
public sealed partial class HandEntryEffectFamily : INodeFamily<EffectDef.MayPutFromHand>
{
    [GeneratedRegex(@"^you may put (?<article>an?) (?<noun>.+?) card(?<bound> with mana value (?<max>[1-9][0-9]*) or less| with equal or lesser mana value)? from your hand onto the battlefield(?<tapped> tapped(?<attacking> and attacking)?)?$")]
    private static partial Regex Words();

    private const string EqualOrLesser = " with equal or lesser mana value";

    public string Id => "effect.hand-entry";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.MayPutFromHand);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 110.5b", "CR 202.3", "CR 205.4", "CR 400.2", "CR 608.2d", "CR 614.12", "CR 614.17"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984521",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.MayPutFromHand? Read(Phrase phrase, IGrammar grammar) => Read(SliceInfo.Lower(phrase.Text));

    /// <summary>The record of the words, which are one instruction without its period.</summary>
    internal static EffectDef.MayPutFromHand? Read(string text)
    {
        if (Words().Match(text) is not { Success: true } match) return null;
        var noun = match.Groups["noun"].Value;
        if (CostModifierFamily.ReadCardWords(noun) is not { } what
            || match.Groups["article"].Value != SliceInfo.Article(noun)) return null;

        QuantityDef? bound = null;
        var stamped = match.Groups["bound"].Value == EqualOrLesser;
        if (stamped)
            bound = new QuantityDef.TriggeringPermanentManaValue();
        else if (match.Groups["max"].Success)
        {
            if (!int.TryParse(match.Groups["max"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var max))
                return null;
            bound = QuantityDef.Of(max);
        }

        var tapped = match.Groups["tapped"].Success;
        var attacking = match.Groups["attacking"].Success;
        // Only the printed pairings: "equal or lesser" is measured from the entry that triggered, and records the ability.
        if (stamped && (tapped || what is not CostSpellFilter.PermanentCard)) return null;
        return new EffectDef.MayPutFromHand(what, bound)
        {
            StampsEntry = stamped,
            EntersTapped = tapped && !attacking,
            EntersTappedAndAttacking = attacking,
        };
    }

    public string Render(EffectDef.MayPutFromHand node, IRenderer renderer) =>
        Words(node) ?? throw new InvalidOperationException($"No wording for {node}.");

    /// <summary>The words of <paramref name="node"/>, or null when this reader has none.</summary>
    internal static string? Words(EffectDef.MayPutFromHand node)
    {
        if (node.MaximumCount is not null || (node.EntersTapped && node.EntersTappedAndAttacking)) return null;
        string bound;
        switch (node.MaximumManaValue)
        {
            case null when !node.StampsEntry:
                bound = "";
                break;
            case QuantityDef.Fixed { Value: > 0 } most when !node.StampsEntry:
                bound = $" with mana value {most.Value.ToString(CultureInfo.InvariantCulture)} or less";
                break;
            case QuantityDef.TriggeringPermanentManaValue
                when node is { StampsEntry: true, EntersTapped: false, EntersTappedAndAttacking: false,
                    What: CostSpellFilter.PermanentCard }:
                bound = EqualOrLesser;
                break;
            default:
                return null;
        }

        string noun;
        try { noun = CostModifierFamily.Print(node.What); }
        catch (InvalidOperationException) { return null; }
        var tapped = node.EntersTappedAndAttacking ? " tapped and attacking" : node.EntersTapped ? " tapped" : "";
        return $"you may put {SliceInfo.Article(noun)} {noun} card{bound} from your hand onto the battlefield{tapped}";
    }
}
