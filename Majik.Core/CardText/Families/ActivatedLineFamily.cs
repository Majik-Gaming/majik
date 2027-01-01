using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The shared frame of an activated line "[costs]: [instruction]." whose costs are rows of
/// <see cref="ActivationCostRows"/> (CR 602.1, 602.2b): the reading through <see cref="ActivatedFrameFamily"/>, the check
/// that the frame prints as the line, the citation and its way back, and the definition and its C#, with the targets the
/// instruction declares (CR 601.2c) and the words it names its own card by. A family supplies the instruction only: <see cref="Candidate"/>, <see cref="ReadInstruction"/>, <see cref="Accepts"/> and
/// <see cref="PartitionOfFrame"/>, and names in <see cref="Earlier"/> the writers whose frames are theirs.
/// </summary>
/// <remarks>
/// A whole paragraph of a one-face permanent is read. A flavor or ability word before a dash is kept (CR 207.2c–d).
/// An instruction with conditioned-activation games can take the printed condition in its timing (CR 602.5b).
/// Abilities of another zone, quotes and unrecognized costs are left to their own families.
/// <para>Citation: <c>partition;line</c>, the commas of the line written <c>%2C</c>, since card records separate citations
/// with commas. A family that keeps an older citation overrides <see cref="Parameters"/> and <see cref="Split"/>.</para>
/// </remarks>
public abstract class ActivatedLineFamily : WholeLineFamily, IAbilitySourceWriter
{
    // A fixture for reading a citation back without its card: of every permanent type a line calls itself by.
    private const string Fixture = "Fixture";
    private const string FixtureTypes = "Artifact Enchantment Land Creature — Aura Equipment Vehicle";

    private protected ActivatedLineFamily(string name, params string[] rules) : base(name, rules)
    {
    }

    /// <summary>A cheap test of the line's words, before the grammar is asked. It allocates nothing.</summary>
    private protected abstract bool Candidate(string line);

    /// <summary>The instruction after the costs, without its last period, or null. A family of two or more instructions
    /// returns <see cref="OrderedSteps.Read"/>'s; the frame prints both.</summary>
    private protected abstract EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar);

    /// <summary>A cheap frame check before a card's ability is printed or written.</summary>
    private protected virtual bool CouldWriteFrame(ActivatedAbilityDef frame) => true;

    /// <summary>Whether the frame's effect and targets are the family's.</summary>
    private protected abstract bool Accepts(ActivatedAbilityDef frame);

    /// <summary>A cheap effect check before the writer visits the frame's costs.</summary>
    private protected virtual bool AcceptsEffect(EffectDef effect) => true;

    /// <summary>The partition of a frame the family accepts.</summary>
    private protected abstract string PartitionOfFrame(ActivatedAbilityDef frame);

    /// <summary>The writers that can print a frame of this shape and keep it: two families never print one ability.</summary>
    private protected virtual IReadOnlyList<IAbilitySourceWriter> Earlier => [];

    /// <summary>Whether another family that writes no ability claims this line of this card, so it is not read here.</summary>
    private protected virtual bool Leaves(CardEntity card, string line) => false;

    /// <summary>Whether the family's games pay this cost. The rows of <see cref="ActivationCostRows"/> unless it says
    /// otherwise.</summary>
    private protected virtual bool AcceptsCost(CostDef cost) => ActivationCostRows.Accepts(cost);

    private protected virtual bool ReadsEnergyCost => false;

    /// <summary>Whether the family's games prove this counted cost reduction with its instruction.</summary>
    private protected virtual bool AcceptsReduction(ActivatedAbilityDef frame, ActivationCostReduction reduction) => false;

    /// <summary>The family's instruction has games with the frame's printed activation condition (CR 602.5b).</summary>
    private protected virtual bool AcceptsCondition(ConditionDef condition) => false;

    /// <summary>Whether <paramref name="words"/>, by which a cost or the instruction names a card, are this source: one
    /// of its own names (CR 201.4, 201.5), never another card's, and never "it", which is what a cost used.</summary>
    private protected virtual bool NamesTheSource(string words, ActivatedAbilityDef frame, CardEntity card) =>
        words != OwnName && SelfReference.IsWholeReference(words, card);

    /// <summary>Whether "it" in the instruction is the source: a cost names the source, and no cost names another object
    /// (CR 201.5).</summary>
    private protected static bool ItIsTheSource(ActivatedAbilityDef frame) =>
        frame.Costs.Any(cost => cost is CostDef.SacrificeSelf or CostDef.RemoveCounters)
        && !frame.Costs.Any(cost => cost is CostDef.Sacrifice or CostDef.Discard or CostDef.ReturnPermanents
            or CostDef.TapPermanents or CostDef.TapTotalPower);

    /// <summary>The words of an instruction no effect family prints in an activation: the family that reads them prints
    /// them, or null for the grammar's own words.</summary>
    private protected virtual string? PrintInstruction(EffectDef effect, IRenderer renderer) => null;

    private protected virtual string Parameters(string partition, string line) => $"{partition};{line}";

    private protected virtual (string Partition, string Line)? Split(string parameters) =>
        parameters.IndexOf(';') is var at and >= 0 ? (parameters[..at], parameters[(at + 1)..]) : null;

    /// <summary>The partition of a reading of this family.</summary>
    public string PartitionOf(LineReading reading) => Split(reading.Parameters)?.Partition ?? "";

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || !Fits(printed.Text) || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var line = printed.Text;
        if (Leaves(card, line)) return null;
        if (Parse(card, line) is not { } frame || !Reads(frame) || Render(frame) != line || !QuoteIsRead(line, frame)) return null;
        if (SelfWords(frame).Any(words => !NamesTheSource(words, frame, card))) return null;
        var reading = new LineReading(Name, Parameters(PartitionOfFrame(frame), line), NameIn(frame))
        {
            NamedSource = NamedQualityWords.SourceFor(line, card),
        };
        // A line that cannot be rebuilt from its reading, or written into a definition, is not claimed.
        return From(reading) is not null && Write(frame, card.Name) is not null ? reading : null;
    }

    /// <summary>The frame a reading stands for, or null when it is not one the family reads.</summary>
    internal ActivatedAbilityDef? From(LineReading reading)
    {
        if (reading.Family != Name || reading.Rest is not null || Split(reading.Parameters) is not var (partition, line)
            || !Fits(line)) return null;
        var card = reading.NamedSource ?? new CardEntity { Name = reading.Self ?? Fixture, TypeLine = FixtureTypes, OracleText = line };
        return Parse(card, line) is { } frame && Reads(frame) && QuoteIsRead(line, frame) && NameIn(frame) == reading.Self
            && PartitionOfFrame(frame) == partition && Render(frame) == line ? frame : null;
    }

    private bool Fits(string line) => Candidate(line) && !line.Contains('\n')
        && (!line.Contains('"') || MayGiveQuote(line));

    // A quoted ability is a whole line of its own inside this one, so a family claims one only for an instruction that reads it.
    private bool QuoteIsRead(string line, ActivatedAbilityDef frame) => !line.Contains('"') || ReadsQuote(frame.Effect);

    private protected virtual bool ReadsQuote(EffectDef effect) => false;

    // Asked before the line is parsed: a family with no instruction for a quote leaves a quoted line unread.
    private protected virtual bool MayGiveQuote(string line) => false;

    private ActivatedAbilityDef? Parse(CardEntity card, string line) =>
        ActivatedFrameFamily.Read(new Phrase(line, card), Grammar.Engine.Start(card), ReadInstruction, allowEnergy: ReadsEnergyCost);

    // A target or cost with no printed wording is no line: a writer asked about any ability answers so.
    private string? Render(ActivatedAbilityDef frame)
    {
        try
        {
            return ActivatedFrameFamily.Render(frame, Grammar.Engine.Start(), (effect, session) =>
                PrintInstruction(effect, session)
                ?? (effect is EffectDef.Instructions steps ? OrderedSteps.Render(steps, session) : session.Render(NodeKind.Effect, effect)));
        }
        catch (InvalidOperationException) { return null; }
    }

    private bool Reads(ActivatedAbilityDef frame)
    {
        if (frame is not { Boast: false, MaxSpeed: false, ActivatedFrom: null, SourceParagraph: null }
            || (frame.Timing.If is { } condition && !AcceptsCondition(condition))
            || (frame.CostsLess is { } reduction && !AcceptsReduction(frame, reduction))
            || frame.Costs.Count == 0 || !AcceptsEffect(frame.Effect)) return false;
        foreach (var cost in frame.Costs)
            if (!AcceptsCost(cost)) return false;
        return Accepts(frame) && !Earlier.Any(writer => writer.TryPrintAbility(frame) is not null);
    }

    // The words the costs and the instruction name the source by.
    private static IEnumerable<string> SelfWords(ActivatedAbilityDef frame)
    {
        foreach (var cost in frame.Costs)
            if (((cost as CostDef.SacrificeSelf)?.PrintedReference ?? (cost as CostDef.ExileSelf)?.PrintedReference
                ?? (cost as CostDef.RemoveCounters)?.PrintedReference
                ?? (cost as CostDef.PutCounters)?.PrintedReference) is { Length: > 0 } reference)
                yield return reference;
        if (frame.Effect.SelfWords is { } words) yield return words;
    }

    // The spelling of the card's own name in the line, when it uses one: a fixture card needs it to read the line back.
    private static string? NameIn(ActivatedAbilityDef frame) =>
        SelfWords(frame).FirstOrDefault(words => !words.StartsWith("this ", StringComparison.OrdinalIgnoreCase)
            && !words.Equals("it", StringComparison.OrdinalIgnoreCase));

    protected override string? PrintLine(LineReading reading) => From(reading) is { } frame ? Render(frame) : null;

    public override string Cite(LineReading node) => base.Cite(node).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (card is not null)
        {
            var matches = ReadDistinctPrintedLines(card).Where(read => Cite(read) == citation).Distinct().Take(2).ToArray();
            return matches is [var only] ? only : null;
        }

        var head = $"{CardRecords.FamilyProofPrefix}{Name}(";
        if (!citation.StartsWith(head, StringComparison.Ordinal) || !citation.EndsWith(')')) return null;
        var reading = new LineReading(Name, citation[head.Length..^1].Replace("%2C", ",", StringComparison.Ordinal));
        return From(reading) is not null ? reading : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        From(reading) is { } frame && Write(frame, reading.Self ?? "") is not null ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && CouldWriteFrame(frame) && Reads(frame) ? Write(frame, cardName) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && CouldWriteFrame(frame) && Reads(frame) ? Render(frame) : null;

    /// <summary>The source of a quoted activated ability another ability gives (CR 113.2c): one with no target, no cost
    /// reduction and no flavor word, or null.</summary>
    internal static string? SourceOf(ActivatedAbilityDef quoted, DefinitionSourceWriter writer)
    {
        if (quoted is not { Targets.Count: 0, CostsLess: null, FlavorWord: null }
            || quoted.Effect.SourceIn(writer) is not { } effect
            || ActivationRestrictionText.Source(quoted.Timing, writer) is not { } timing) return null;
        var costs = new List<string>(quoted.Costs.Count);
        foreach (var cost in quoted.Costs)
        {
            if (ActivationCostSource.Write(cost, "", writer.Namespaces) is not { } source) return null;
            costs.Add(source);
        }
        return $"new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}), default,\n            {effect}, {timing})";
    }

    private protected virtual string CostSourceSeparator => ", ";

    private AbilitySourceCall? Write(ActivatedAbilityDef frame, string cardName)
    {
        var writer = SourceWriter(frame, cardName);
        return FrameSource(frame, writer, CostSourceSeparator) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }

    internal static string? StaticGrantSource(ActivatedAbilityDef frame, DefinitionSourceWriter outer)
    {
        var writer = SourceWriter(frame, outer.CardName);
        var source = FrameSource(frame, writer, ", ");
        if (source is not null) outer.Namespaces.UnionWith(writer.Namespaces);
        return source;
    }

    private static DefinitionSourceWriter SourceWriter(ActivatedAbilityDef frame, string cardName) =>
        new(cardName, turnChangeFilters:
            frame.Effect is EffectDef.ModifyPt or EffectDef.GrantKeywords or EffectDef.GrantQuotedThisTurn or EffectDef.Sequence
                or EffectDef.WhereX { AmountPlacement: not null } or EffectDef.Destroy);

    private static string? FrameSource(ActivatedAbilityDef frame, DefinitionSourceWriter writer, string costSeparator)
    {
        var costs = new List<string>(frame.Costs.Count);
        foreach (var cost in frame.Costs)
        {
            if (ActivationCostSource.Write(cost, writer.CardName, writer.Namespaces) is not { } source) return null;
            costs.Add(source);
        }

        var targets = new List<string>(frame.Targets.Count);
        foreach (var target in frame.Targets)
        {
            if (TargetSpecSource.TryWrite(target, writer, frame.Effect, targets.Count) is not { } source) return null;
            targets.Add(source);
        }

        if (frame.Effect.SourceIn(writer) is not { } effect
            || ActivationRestrictionText.Source(frame.Timing, writer) is not { } timing) return null;
        if (targets.Count > 0) writer.Namespaces.UnionWith(["Majik.Core.CardText.Families", "Majik.Core.Targeting"]);
        // CR 207.2d: a flavor word has no rules meaning, and is printed.
        var word = frame.FlavorWord is null ? "" : $", {DefinitionLiterals.Literal(frame.FlavorWord)}";
        var initializer = "";
        if (frame.CostsLess is { } reduction)
        {
            if (QuantitySource.Write(reduction.Count, writer) is not { } count) return null;
            writer.Namespaces.Add("Majik.Core.Layers");
            initializer = $" {{ CostsLess = new ActivationCostReduction({DefinitionLiterals.Number(reduction.GenericEach)}, {count}) }}";
        }
        return $"new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(costSeparator, costs)}),\n"
            + $"            {(targets.Count == 0 ? "default" : $"Seq.Of({string.Join(", ", targets)})")},\n"
            + $"            {effect}, {timing}{word}){initializer}";
    }
}
