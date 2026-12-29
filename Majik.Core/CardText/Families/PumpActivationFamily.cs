using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"[costs]: [object or group] gets +N/+N / gains [keywords] until end of turn." An activation whose whole effect is
/// one of the changes of <see cref="TurnChangeRows"/> (CR 602.2b, 611.2c, 613.1f, 613.4c, 514.2).</summary>
/// <remarks>
/// The family reads a whole unconditional paragraph of a one-face permanent through <see cref="ActivatedFrameFamily"/>. The
/// affected object is the card itself, one target permanent, or a group that is fixed once as the ability resolves. The costs
/// are fixed mana, {T}, sacrificing the source or one other permanent, discarding one card, paying life and removing counters
/// from the source. The activation may be restricted to once each turn, to sorcery timing or to its controller's turn. A
/// condition, boast, max speed, X and any cost that taps other permanents are refused.
/// <para>A frame that an earlier activation family prints (<see cref="PumpUntilEndOfTurnFamily"/> and the others of
/// <c>Earlier</c>) stays that family's.</para>
/// <para>Citation: <c>partition;line</c>, the commas of the line written <c>%2C</c>.</para>
/// </remarks>
public sealed class PumpActivationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "pump-activation";
    internal const string Self = "self";
    internal const string Target = "target";
    internal const string Group = "group";
    private const string Duration = " " + UntilEndOfTurnFamily.Words + ".";

    public PumpActivationFamily() : base(FamilyName, "CR 602.2", "CR 602.2b", "CR 601.2h", "CR 608.2b", "CR 611.2c",
        "CR 613.1f", "CR 613.4c", "CR 514.2", "CR 400.7", "CR 113.7a") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352460973",
        Form = ProofForm.Scenarios,
        Partitions = [Self, Target, Group],
        Exclusions =
        [
            new(Scenario.Replacement, "CR 611.1, 614.1: a power or keyword change is a continuous effect, not an event.", Self),
            new(Scenario.Replacement, "CR 611.1, 614.1: a power or keyword change is a continuous effect, not an event.", Target),
            new(Scenario.Replacement, "CR 611.1, 614.1: a power or keyword change is a continuous effect, not an event.", Group),
        ],
    };

    // Keep the common binder and catalog misses out of the grammar.
    private static bool Candidate(string line) =>
        (line.EndsWith(Duration, StringComparison.Ordinal) || line.Contains(Duration + " Activate only ", StringComparison.Ordinal))
        && line.Contains(": ", StringComparison.Ordinal) && !line.Contains('\n') && !line.Contains('"')
        && (line.Contains(" get", StringComparison.Ordinal) || line.Contains(" gain", StringComparison.Ordinal))
        && !Unproved.Any(word => line.Contains(word, StringComparison.OrdinalIgnoreCase));

    // Objects picked by combat status, attachment, name or a shared characteristic: the games do not arrange them yet.
    // The last row only keeps lines TurnChangeRows refuses anyway out of the grammar.
    private static readonly string[] Unproved =
        ["attacking", "blocking", "blocked", "attacked", "enchanted", "equipped", "named ", "same name", "share",
         "{X}", "+X/", "-X/", "/+X", "/-X", "for each", "protection from", "becomes"];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || ReadFrame(card, printed.Text) is not { } frame) return null;
        var self = NameIn(frame);
        // A line with no definition form is not claimed. The frame is not read again from the reading here, which would
        // double the cost of every claimed line: EveryClaimedLinePrintsBackExactly rebuilds each line of the pool.
        return Write(frame, self ?? "") is not null
            ? new LineReading(Name, $"{PartitionOfFrame(frame)};{printed.Text}", self) : null;
    }

    /// <summary>The frame of an unconditional printed line, for a card built from its text. A land listed in
    /// <see cref="LandsBuiltByDefinition"/> keeps its definition, so its lines are not bound here.</summary>
    internal static ActivatedAbilityDef? ReadFrame(CardEntity card, PrintedLine printed) =>
        printed.Face is null && card.Faces.Count == 0 && !LandsBuiltByDefinition.Names.Contains(card.Name)
            && LineText.IsUnconditional(printed) && PrintedLines.Contains(card, printed)
            ? ReadFrame(card, printed.Text) : null;

    private static ActivatedAbilityDef? ReadFrame(CardEntity card, string line)
    {
        if (!Candidate(line) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var frame = Parse(card, line);
        if (frame is null || !Accepts(frame) || Render(frame) != line) return null;
        var change = TurnChangeRows.Of(frame.Effect)!;
        if (change.Who is Affected.ThisObject { PrintedReference: var reference })
        {
            var (power, toughness) = (change.Power, change.Toughness);
            if (reference is null || reference == OwnName || !SelfReference.IsWholeReference(reference, card)
                || (power != 0 || toughness != 0) && !LineText.IsA(card, "Creature")) return null;
        }
        return NameIn(frame) is { } name && !SelfReference.IsWholeReference(name, card) ? null : frame;
    }

    // A frame another family prints is that family's, or two families would print one ability.
    private static readonly IAbilitySourceWriter[] Earlier =
    [
        new PumpUntilEndOfTurnFamily(), new SelfPtTradeFamily(), new SelfKeywordGrantFamily(), new TapCostEffectFamily(),
        new CommanderLifelinkFamily(), new SacrificeForCreatureHasteFamily(),
    ];

    private static bool OwnedElsewhere(ActivatedAbilityDef frame) => Earlier.Any(writer => writer.TryPrintAbility(frame) is not null);

    // The shared activation reader comes after this family and the families that it defers to.
    internal static bool OwnsTurnChange(ActivatedAbilityDef frame) =>
        OwnedElsewhere(frame) || Accepts(frame, checkEarlier: false) && Render(frame) is { } line && Candidate(line);

    private static ActivatedAbilityDef? Parse(CardEntity? card, string line) =>
        ActivatedFrameFamily.Read(new Phrase(line, card), Grammar.Engine.Start(card),
            static (body, session) => session.Read<EffectDef>(NodeKind.Effect, body));

    // A target or cost with no printed wording is no line of this family: a writer asked about any ability answers so.
    private static string? Render(ActivatedAbilityDef frame)
    {
        try { return Grammar.Engine.Start().Render(NodeKind.Ability, frame); }
        catch (InvalidOperationException) { return null; }
    }

    private static bool Accepts(ActivatedAbilityDef frame, bool checkEarlier = true)
    {
        if (frame.Boast || frame.MaxSpeed || frame.ActivatedFrom is not null || frame.Timing.If is not null || frame.CostsLess is not null
            || frame.Costs.Count == 0 || !frame.Costs.All(AcceptsCost) || TurnChangeRows.Of(frame.Effect) is not { Amount: null } change
            || change.Who is Affected.AttachedHost || TurnChangeRows.DurationFirst(frame.Effect)
            || checkEarlier && OwnedElsewhere(frame))
            return false;
        // A line that changes its source names it; without the words there is nothing to print.
        if (change.Who is Affected.ThisObject { PrintedReference: null }) return false;
        // A source that is sacrificed to pay cannot be what its own ability changes (CR 400.7).
        if (change.Who is Affected.ThisObject && frame.Costs.Any(cost => cost is CostDef.SacrificeSelf)) return false;
        return change.Who is Affected.Target
            ? frame.Targets is [{ Min: 1, Max: 1, Filter: ZoneSelector { Zone: ZoneType.Battlefield } }]
            : frame.Targets.Count == 0;
    }

    private static bool AcceptsCost(CostDef cost) =>
        cost is CostDef.Mana mana ? ManaCostFamily.IsFixedCost(mana.Cost)
        : cost is CostDef.TapSelf or CostDef.SacrificeSelf or CostDef.Life or CostDef.RemoveCounters
            or CostDef.Sacrifice { Count: 1, Group: null } or CostDef.Discard { Count: 1, Filter: null, Group: null };

    private static string PartitionOfFrame(ActivatedAbilityDef frame)
    {
        var who = TurnChangeRows.Of(frame.Effect)!.Who;
        return who is Affected.ThisObject ? Self : who is Affected.Target ? Target : Group;
    }

    // The spelling of the card's own name in the line, when it uses one: a fixture card needs it to read the line back.
    private static string? NameIn(ActivatedAbilityDef frame) =>
        frame.Costs.Select(cost => (cost as CostDef.SacrificeSelf)?.PrintedReference
                ?? (cost as CostDef.RemoveCounters)?.PrintedReference)
            .Append(TurnChangeRows.Of(frame.Effect)!.Who.SelfWords)
            .FirstOrDefault(words => words is not null && !words.StartsWith("this ", StringComparison.OrdinalIgnoreCase));

    internal static ActivatedAbilityDef? From(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Rest: null }) return null;
        var split = reading.Parameters.IndexOf(';');
        if (split < 0) return null;
        var line = reading.Parameters[(split + 1)..];
        if (!Candidate(line)) return null;
        var card = new CardEntity { Name = reading.Self ?? "Fixture", TypeLine = "Artifact Enchantment Land Creature — Aura", OracleText = line };
        return Parse(card, line) is { } frame && Accepts(frame) && NameIn(frame) == reading.Self
            && PartitionOfFrame(frame) == reading.Parameters[..split] && Render(frame) == line ? frame : null;
    }

    public static string PartitionOf(LineReading reading) => reading.Parameters[..reading.Parameters.IndexOf(';')];

    protected override string? PrintLine(LineReading reading) => From(reading) is { } frame ? Render(frame) : null;

    // Card records separate citations with commas, and costs and keyword lists hold them.
    public override string Cite(LineReading node) => base.Cite(node).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (card is not null)
        {
            var matches = ReadDistinctPrintedLines(card).Where(read => Cite(read) == citation).Distinct().Take(2).ToArray();
            return matches is [var only] ? only : null;
        }

        const string head = CardRecords.FamilyProofPrefix + FamilyName + "(";
        if (!citation.StartsWith(head, StringComparison.Ordinal) || !citation.EndsWith(')')) return null;
        var reading = new LineReading(Name, citation[head.Length..^1].Replace("%2C", ",", StringComparison.Ordinal));
        return From(reading) is not null ? reading : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        From(reading) is { } frame && Write(frame, reading.Self ?? "") is not null ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && Accepts(frame) && Render(frame) is { } line && Candidate(line)
            ? Write(frame, cardName) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Accepts(frame) && Render(frame) is { } line && Candidate(line) ? line : null;

    private static AbilitySourceCall? Write(ActivatedAbilityDef frame, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName, turnChangeFilters: true);
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var costs = frame.Costs.Select(cost => ActivationCostSource.Write(cost, cardName, namespaces)).ToArray();
        var targets = frame.Targets.Select(target => TargetSpecSource.TryWrite(target, writer)).ToArray();
        if (costs.Any(cost => cost is null) || targets.Any(target => target is null)
            || frame.Effect.SourceIn(writer) is not { } effect || TimingSource(frame.Timing) is not { } timing) return null;
        namespaces.UnionWith(writer.Namespaces);
        if (targets.Length > 0) namespaces.UnionWith(["Majik.Core.CardText.Families", "Majik.Core.Targeting"]);
        var word = frame.FlavorWord is { } flavor ? $", {DefinitionLiterals.Literal(flavor)}" : "";
        return AbilitySourceCall.Needing(
            $"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}),\n"
            + $"            {(targets.Length == 0 ? "default" : $"Seq.Of({string.Join(", ", targets)})")},\n"
            + $"            {effect}, {timing}{word}))", [.. namespaces]);
    }

    private static string? TimingSource(TimingDef timing) =>
        timing == TimingDef.AnyTime ? "TimingDef.AnyTime"
        : timing == TimingDef.Sorcery ? "TimingDef.Sorcery"
        : timing == TimingDef.OncePerTurn ? "TimingDef.OncePerTurn"
        : timing.If is null ? $"TimingDef.Of(ActivationWindow.{timing.Window}, ActivationLimit.{timing.Limit})" : null;
}
