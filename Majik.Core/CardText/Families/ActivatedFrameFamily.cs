using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The activated frame, "[cost], [cost]: [effect]." (CR 602.1): the costs are the comma-separated parts in printed order,
/// the effect the instruction after the colon. Each part is read by the grammar; the targets are those the sentence names, in the order
/// the grammar declared them (CR 602.2b). The frame reads the Boast and Max speed prefixes and supported
/// activation restrictions (CR 602.5b, 602.5d).
/// </summary>
public sealed partial class ActivatedFrameFamily : INodeFamily<ActivatedAbilityDef>
{
    private const string ReductionPrefix = ". This ability costs {";

    [GeneratedRegex(@"^([1-9][0-9]*)\} less to activate for each ([^.\r\n]+)\.\z")]
    private static partial Regex CountedReduction();

    [GeneratedRegex(@"^(?:(?<word>[A-Z][A-Za-z' -]+?) — )?(?<cost>[^:—]+): (?<effect>[^:]+?)\.(?: (?<rider>(?:" + ActivationRestrictionText.Prefix + "|" + ActivationRestrictionText.SharedPrefix + @")[^.:\r\n]*)\.)?$")]
    private static partial Regex Printed();

    /// <summary>Ability words (CR 207.2c) and the keywords newer than the engine's list: with the keywords of CR 702
    /// (<see cref="KeywordNames"/>), the words before a dash that a rule or a printed condition goes with.</summary>
    private static readonly FrozenSet<string> AbilityWords = new[]
    {
        "Adamant", "Bloodrush", "Channel", "Cohort", "Corrupted", "Coven", "Delirium", "Domain", "Enrage", "Federation", "Ferocious", "Formidable",
        "Grandeur", "Hellbent", "Imprint", "Kinship", "Landfall", "Magecraft", "Metalcraft", "Morbid", "Paradox", "Parley", "Power-up", "Radiance",
        "Raid", "Renew", "Strange new worlds", "Threshold",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The ability words whose lines a printed "Activate only if" condition stands behind, as they print in the pool (CR 207.2c).
    /// Not the keywords that are ability words in name and activate from another zone (Channel, Bloodrush, Grandeur, Renew).</summary>
    private static readonly FrozenSet<string> ConditionWords = new[]
    {
        "Coven", "Corrupted", "Delirium", "Ferocious", "Formidable", "Hellbent", "Metalcraft", "Morbid", "Raid", "Threshold",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The ability words that only label what their line says (CR 207.2c): every activated line of the pool that prints one
    /// states its whole effect and any restriction in its own words, so the line is read by its text. "Strange new worlds" labels the
    /// count of differently named lands, "Domain" the count of basic land types and "Radiance" the others that share a color,
    /// which each line spells out.</summary>
    private static readonly FrozenSet<string> LabelWords =
        new[] { "Domain", "Radiance", "Strange new worlds" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The word before a dash is more than flavor: the ability that follows is restricted by it or is not activated from the
    /// battlefield, and the line is not read. Any other is a flavor word, which has no rules meaning (CR 207.2d).</summary>
    internal static bool IsRulesWord(string word) => KeywordNames.TryCanonical(word, out _) || AbilityWords.Contains(word);

    /// <summary>Whether the word is one of the ability words the frames know (CR 207.2c): it has no rules meaning of its own.</summary>
    internal static bool IsAbilityWord(string word) => AbilityWords.Contains(word);

    public string Id => "frame.activated";

    public NodeKind Kind => NodeKind.Ability;

    public Type NodeType => typeof(ActivatedAbilityDef);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 602.1", "CR 602.2", "CR 602.5a", "CR 602.5b", "CR 602.5d", "CR 118.3", "CR 118.7a", "CR 601.2f"],
        Item = SliceInfo.Item,
        Form = ProofForm.Scenarios,
        Partitions = ["unrestricted", "restricted", "conditioned"],
    };

    public ActivatedAbilityDef? Read(Phrase phrase, IGrammar grammar) =>
        Read(phrase, grammar, static (body, session) => session.Read<EffectDef>(NodeKind.Effect, body));

    internal static ActivatedAbilityDef? Read(Phrase phrase, IGrammar grammar, Func<Phrase, IGrammar, EffectDef?> readEffect,
        bool fromGraveyard = false, bool allowEnergy = false)
    {
        var text = phrase.Text;
        if (!ReadReduction(ref text, out var reduction)) return null;
        var shape = Unquoted(text);
        if (Printed().Match(shape) is not { Success: true } m) return null;
        // The words are cut from the line itself at the places the shape matched them.
        string Words(Group group) => text.Substring(group.Index, group.Length);
        var word = m.Groups["word"].Success ? m.Groups["word"].Value : null;
        var boast = word == Keywords.BoastAbility.Keyword;
        var maxSpeed = word == Keywords.SpeedRules.MaxSpeed;
        var rider = m.Groups["rider"];
        var timing = TimingDef.AnyTime;
        if (rider.Success)
        {
            if (boast || ActivationRestrictionText.ReadSentence(Words(rider), phrase.Card) is not { } restriction) return null;
            timing = restriction;
        }

        // An ability word has no rules meaning (CR 207.2c): the line it stands before does what its words say. One that stands
        // before the condition it is named for is that line's flavor; with no condition it hides a rule, and the line is not read.
        if (!boast && !maxSpeed && word is not null && IsRulesWord(word) && !LabelWords.Contains(word)
            && !(timing.If is not null && ConditionWords.Contains(word))) return null;
        var costs = new List<CostDef>();
        foreach (var part in SplitCosts(Words(m.Groups["cost"]), phrase.Card?.Name))
        {
            var cost = allowEnergy && part.StartsWith("Pay {E}", StringComparison.Ordinal) ? FixedManaActivation.ReadResource(part)
                : grammar.Read<CostDef>(NodeKind.Cost, phrase with { Text = part });
            if (cost is null) return null;
            costs.Add(cost);
        }

        if (costs.Contains(CostDef.ExileSelf.FromGraveyard) && !fromGraveyard) return null;
        var instruction = Words(m.Groups["effect"]);
        var effect = (instruction.StartsWith("When you next cast ", StringComparison.Ordinal)
                ? CopyNextInstantOrSorceryRow.ReadActivated(SliceInfo.Lower(instruction))
                : null)
            ?? readEffect(phrase with
            {
                Text = instruction,
                AnnouncesTargetComparisonX = costs.Any(SimpleActivationFamily.PaysTokenBatchX),
                ReadsPaidCreature = (instruction.Contains(" life equal to ", StringComparison.Ordinal)
                    || TokenBatchCount.Starts(instruction) && ObjectAmountWords.NamesSacrificedCreature(instruction))
                    && ObjectAmountCosts.PaysOneCreature(costs),
            }, grammar);
        if (effect is null) return null;
        return new ActivatedAbilityDef(new Seq<CostDef>(costs), new Seq<Targeting.TargetSpec>(grammar.Targets), effect,
            timing, boast || maxSpeed ? null : word)
        {
            Boast = boast, MaxSpeed = maxSpeed, CostsLess = reduction,
            ActivatedFrom = fromGraveyard ? Zones.ZoneType.Graveyard : null,
        };
    }

    /// <summary>Whether the line's quoted words stand behind "gain": an ability something gains (CR 113.2c).</summary>
    internal static bool GivesQuote(string line) =>
        line.IndexOf(" gain", StringComparison.Ordinal) is >= 0 and var at && at < line.IndexOf('"', StringComparison.Ordinal);

    /// <summary>The line with the words of each quoted ability blanked, so a colon or a period of the quote is no part of
    /// the frame around it. A line that ends with a quoted sentence is closed by the quote's own period.</summary>
    private static string Unquoted(string text)
    {
        if (!GivesQuote(text)) return text;
        var shape = text.ToCharArray();
        var quoted = false;
        for (var i = 0; i < shape.Length; i++)
            if (shape[i] == '"') quoted = !quoted;
            else if (quoted) shape[i] = 'x';
        return new string(shape) + (text.EndsWith(".\"", StringComparison.Ordinal) ? "." : "");
    }

    internal static bool ReadReduction(ref string text, out ActivationCostReduction? reduction)
    {
        reduction = null;
        if (text.IndexOf(ReductionPrefix, StringComparison.Ordinal) is not (>= 0 and var tail)) return true;
        if (CountedReduction().Match(text[(tail + ReductionPrefix.Length)..]) is not { Success: true } match
            || !int.TryParse(match.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var each))
            return false;
        var noun = match.Groups[2].Value;
        if (!HasReductionGame(noun) || CountNoun.Read(noun, plural: false) is not { } count) return false;
        reduction = new ActivationCostReduction(each, count);
        text = text[..(tail + 1)];
        return true;
    }

    // CR 118.3, 201.5: the separators join costs. Commas inside the source's printed name stay in its cost.
    private static IReadOnlyList<string> SplitCosts(string text, string? sourceName)
    {
        if (sourceName is null || !sourceName.Contains(", ", StringComparison.Ordinal)) return text.Split(", ");
        var nameAt = text.IndexOf(sourceName, StringComparison.Ordinal);
        if (nameAt < 0) return text.Split(", ");

        var parts = new List<string>();
        var start = 0;
        for (var comma = text.IndexOf(", ", StringComparison.Ordinal); comma >= 0;
            comma = text.IndexOf(", ", comma + 2, StringComparison.Ordinal))
        {
            while (nameAt >= 0 && comma >= nameAt + sourceName.Length)
                nameAt = text.IndexOf(sourceName, nameAt + sourceName.Length, StringComparison.Ordinal);
            if (nameAt >= 0 && comma >= nameAt) continue;
            parts.Add(text[start..comma]);
            start = comma + 2;
        }
        parts.Add(text[start..]);
        return parts;
    }

    public string Render(ActivatedAbilityDef node, IRenderer renderer) =>
        Render(node, renderer, static (effect, session) => session.Render(NodeKind.Effect, effect));

    internal static string Render(ActivatedAbilityDef node, IRenderer renderer, Func<EffectDef, IRenderer, string> renderEffect)
    {
        if (node.ActivatedFrom is not null || (node.Boast && node.Timing != TimingDef.AnyTime))
            throw new InvalidOperationException("The frame does not read zone clauses or restrictions on boast.");
        renderer.UseTargets([.. node.Targets]);
        var costs = string.Join(", ", node.Costs.Select(cost => cost is CostDef.Energy ? cost.ResourcePrice()!.Value.Words : renderer.Render(NodeKind.Cost, cost)));
        var word = node.Boast ? Keywords.BoastAbility.Keyword : node.MaxSpeed ? Keywords.SpeedRules.MaxSpeed : node.FlavorWord;
        var restriction = ActivationRestrictionText.Print(node.Timing, renderer);
        var reduction = node.CostsLess is { } less ? PrintReduction(less) : "";
        var instruction = node.Effect is EffectDef.CopyNextInstantOrSorcery copy
            ? CopyNextInstantOrSorceryRow.Print(copy.UsesIt, copy.Joined)
            : renderEffect(node.Effect, renderer);
        var end = instruction.EndsWith(".\"", StringComparison.Ordinal) ? "" : ".";
        return $"{(word is null ? "" : word + " — ")}{costs}: {SliceInfo.Sentence(instruction)}{end}{(restriction.Length == 0 ? "" : " ")}{restriction}{reduction}";
    }

    // These counts have activation games. A noun read for another purpose has no claim here until a game pays its reduced cost.
    internal static bool HasReductionGame(string noun) => noun is "other artifact you control" or "Island you control" or "Shrine you control" or "legendary creature you control";

    internal static string PrintReduction(ActivationCostReduction reduction) =>
        CountNoun.Print(reduction.Count, plural: false) is { } noun && HasReductionGame(noun)
            ? FormattableString.Invariant($" This ability costs {{{reduction.GenericEach}}} less to activate for each {noun}.")
            : throw new InvalidOperationException("This quantity has no wording as an activation cost reduction.");
}
