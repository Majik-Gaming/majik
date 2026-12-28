using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You may put a (kind of card) from your hand onto the battlefield", tapped, or tapped and attacking: the whole
/// instruction, "may" included (CR 400.2, 608.2d), with its mana value bound (CR 202.3). Nothing is targeted. The noun is
/// <see cref="CostModifierFamily.ReadCardWords"/>'s. Conditional counters are part of this entry (CR 614.12).
/// </summary>
public sealed partial class HandEntryEffectFamily : INodeFamily<EffectDef.MayPutFromHand>
{
    [GeneratedRegex(@"^you may put (?:(?<article>an?)|up to (?<count>one|two|three|four|five|X)) (?<noun>.+?) card(?<plural>s)?(?<bound> with mana value (?<max>[1-9][0-9]*) or less| with equal or lesser mana value)?(?<size> with total power and toughness (?<total>[1-9][0-9]*) or less)? from your hand onto the battlefield(?<tapped> tapped(?<attacking> and attacking)?)?$")]
    private static partial Regex Words();

    private const string EqualOrLesser = " with equal or lesser mana value";

    public string Id => "effect.hand-entry";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.MayPutFromHand);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 110.5b", "CR 122.6", "CR 202.3", "CR 205.4", "CR 400.2", "CR 400.7", "CR 608.2d", "CR 611.2c", "CR 614.12", "CR 614.17", "CR 702.10"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984521",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.MayPutFromHand? Read(Phrase phrase, IGrammar grammar) => Read(SliceInfo.Lower(phrase.Text));

    /// <summary>The record of one entry instruction without its final period.</summary>
    internal static EffectDef.MayPutFromHand? Read(string text, bool bindsX = false)
    {
        var qualifier = text.IndexOf(". ", StringComparison.Ordinal);
        if (Words().Match(qualifier < 0 ? text : text[..qualifier]) is not { Success: true } match) return null;
        var noun = match.Groups["noun"].Value;
        if (CostModifierFamily.ReadCardWords(noun) is not { } what) return null;
        var counted = match.Groups["count"].Success;
        var readsX = counted && match.Groups["count"].Value == "X";
        if (readsX && !bindsX) return null;
        var count = counted && !readsX ? LineText.NumberOf(match.Groups["count"].Value) : 1;
        if ((readsX || count != 1) != match.Groups["plural"].Success
            || (!counted && match.Groups["article"].Value != SliceInfo.Article(noun))) return null;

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
        if (match.Groups["size"].Success)
        {
            if (counted || bound is not null || what is not CostSpellFilter.Type { Value: Cards.Types.CardType.Creature }
                || !int.TryParse(match.Groups["total"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var total))
                return null;
            what = new CostSpellFilter.CreatureTotalPowerToughnessAtMost(total);
        }

        var attacking = match.Groups["attacking"].Success;
        // Only the printed pairings: "equal or lesser" is measured from the entry that triggered, and records the ability.
        if (stamped && (tapped || what is not CostSpellFilter.PermanentCard)) return null;
        if (counted && (bound is not null || attacking)) return null;
        var put = new EffectDef.MayPutFromHand(what, bound)
        {
            MaximumCount = readsX ? QuantityDef.AnnouncedX : counted ? QuantityDef.Of(count) : null,
            StampsEntry = stamped,
            EntersTapped = tapped && !attacking,
            EntersTappedAndAttacking = attacking,
        };
        if (qualifier < 0) return put;
        var rider = text[(qualifier + 2)..];
        var counters = HandEntryCounterWords.Read(put, rider);
        if (counters.Count != 0) return put with { AdditionalCounters = counters };
        return HandEntryHasteWords.Read(put, rider);
    }

    internal static string Question(EffectDef.MayPutFromHand node, int? limit)
    {
        var words = Words(node, limit) ?? Words(node with { What = new CostSpellFilter.PermanentCard() }, limit)
            ?? "you may put a card from your hand onto the battlefield";
        return $"{SliceInfo.Sentence(words)}, or choose none";
    }

    public string Render(EffectDef.MayPutFromHand node, IRenderer renderer) =>
        Words(node) ?? throw new InvalidOperationException($"No wording for {node}.");

    /// <summary>The words of <paramref name="node"/>, or null when this reader has none.</summary>
    internal static string? Words(EffectDef.MayPutFromHand node) => Words(node, choiceLimit: null);

    private static string? Words(EffectDef.MayPutFromHand node, int? choiceLimit)
    {
        if (node.EntersTapped && node.EntersTappedAndAttacking) return null;
        var most = node.MaximumManaValue;
        string bound;
        if (most is null && !node.StampsEntry)
            bound = "";
        else if (most is QuantityDef.Fixed { Value: > 0 } printed && !node.StampsEntry)
            bound = $" with mana value {printed.Value.ToString(CultureInfo.InvariantCulture)} or less";
        else if (most is QuantityDef.TriggeringPermanentManaValue
            && node is { StampsEntry: true, EntersTapped: false, EntersTappedAndAttacking: false, What: CostSpellFilter.PermanentCard })
            bound = EqualOrLesser;
        else
            return null;

        string noun;
        if (node.What is CostSpellFilter.CreatureTotalPowerToughnessAtMost size)
        {
            if (size.Maximum <= 0 || node.MaximumCount is not null || bound.Length != 0) return null;
            noun = "creature";
            bound = $" with total power and toughness {size.Maximum.ToString(CultureInfo.InvariantCulture)} or less";
        }
        else
        {
            try { noun = CostModifierFamily.Print(node.What); }
            catch (InvalidOperationException) { return null; }
        }
        var tapped = node.EntersTappedAndAttacking ? " tapped and attacking" : node.EntersTapped ? " tapped" : "";
        var selection = $"{SliceInfo.Article(noun)} {noun} card";
        if (choiceLimit is { } limit)
        {
            var number = LineText.NumberWord(limit) ?? limit.ToString(CultureInfo.InvariantCulture);
            selection = $"up to {number} {noun} card{(limit == 1 ? "" : "s")}";
        }
        else if (node.MaximumCount is not null)
        {
            if (node is not { MaximumManaValue: null, StampsEntry: false, EntersTappedAndAttacking: false }) return null;
            if (node.MaximumCount is QuantityDef.X) selection = $"up to X {noun} cards";
            else if (node.MaximumCount is QuantityDef.Fixed { Value: > 0 } count
                && LineText.NumberWord(count.Value) is { } number)
                selection = $"up to {number} {noun} card{(count.Value == 1 ? "" : "s")}";
            else return null;
        }

        var qualifier = node.HasteDuration is not null ? HandEntryHasteWords.Print(node)
            : node.AdditionalCounters.Count == 0 ? "" : HandEntryCounterWords.Print(node);
        return qualifier is null ? null : $"you may put {selection}{bound} from your hand onto the battlefield{tapped}{qualifier}";
    }
}
