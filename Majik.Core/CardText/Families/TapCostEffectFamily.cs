using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"[costs, tap permanents you control]: [one object] gets +N/+N / gains [keyword] until end of turn." An activation
/// paid by tapping other permanents, with a power and toughness change or a granted keyword (CR 602.2b, 701.26a, 613.4c,
/// 613.1f, 514.2).</summary>
/// <remarks>
/// The family reads a whole unconditional paragraph of a permanent whose costs hold exactly one
/// <see cref="CostDef.TapPermanents"/>, beside mana and {T}; a line with no such part is another family's. The object is the
/// card itself or one target. The same cost with a combat restriction is <see cref="CombatRestrictionThisTurnFamily"/>'s.
/// <para>Citation: <c>verb;costs;subject;change</c>, with <c>;restriction sentence</c> where the line has one; the subject is
/// <c>this</c> for the card itself.</para>
/// </remarks>
public sealed class TapCostEffectFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "tap-cost-effect";
    internal const string Pump = "pump";
    internal const string Grant = "grant";
    private const string Self = "this";
    private const string CostWords = " untapped ";
    private const string Duration = " " + UntilEndOfTurnFamily.Words + ".";

    public TapCostEffectFamily() : base(FamilyName,
        "CR 602.2", "CR 602.2b", "CR 601.2h", "CR 701.26a", "CR 302.6", "CR 608.2b", "CR 611.2a", "CR 613.1f", "CR 613.4c", "CR 514.2") =>
        Info = Info with { Item = "Majik-Gaming/majik#6325", Form = ProofForm.Scenarios, Partitions = [Pump, Grant],
            Exclusions =
            [
                new(Scenario.Replacement, "CR 611.1, 614.1: a power change is a continuous effect, not an event.", Pump),
                new(Scenario.Replacement, "CR 611.1, 614.1: a granted keyword is a continuous effect, not an event.", Grant),
            ] };

    // Keep the common binder and catalog misses out of the grammar: a line without the cost and the duration costs a search.
    private static bool Candidate(string text) => text.Contains(CostWords, StringComparison.Ordinal)
        && text.Contains(Duration, StringComparison.Ordinal) && text.Contains(':');

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !Candidate(text)) return null;
        var bare = LineText.Bare(text);
        if (LineText.UnconditionalParagraph(card, bare) is not { } paragraph || LineText.FaceEntity(card, paragraph.Face) is not { } face
            || ReadFrame(face, paragraph.Text, out var shape) is null)
            return null;
        return new LineReading(Name, shape.Parameters, shape.PrintedSelf, paragraph.Face);
    }

    // The binder already has a single face and has checked its paragraph boundaries.
    internal static ActivatedAbilityDef? ReadFrame(CardEntity card, string line) => ReadFrame(card, line, out _);

    private static ActivatedAbilityDef? ReadFrame(CardEntity card, string line, out Shape shape)
    {
        shape = default;
        if (!Candidate(line) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var frame = Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(line, card, out _);
        if (frame is null || Match(frame) is not { } match || Render(frame) != line) return null;
        shape = match;
        return frame;
    }

    private static string Render(ActivatedAbilityDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    protected override string? PrintLine(LineReading reading)
    {
        if (FrameOf(reading) is not { } frame) return null;
        var line = Render(frame);
        return reading.Rest is { } face ? $"{face}: {line}" : line;
    }

    // Card records separate citations with commas, and the costs and signed numbers hold both commas and plus signs.
    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (card is null) return base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal));
        var matches = ReadDistinctPrintedLines(card).Where(read => Cite(read) == citation).Distinct().Take(2).ToArray();
        return matches is [var only] ? only : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading) is { } frame && Write(frame, reading.Self ?? "") is not null ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && Match(frame) is not null ? Write(frame, cardName) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Match(frame) is not null ? Render(frame) : null;

    /// <summary>The frame a reading stands for, or null when its parameters are not ones the family reads.</summary>
    private static ActivatedAbilityDef? FrameOf(LineReading reading)
    {
        if (reading.Family != FamilyName) return null;
        var parts = reading.Parameters.Split(';');
        if (parts.Length is not (4 or 5)) return null;

        var session = Grammar.Engine.Start();
        var costs = new List<CostDef>();
        foreach (var part in parts[1].Split(", "))
        {
            if (session.Read<CostDef>(NodeKind.Cost, new Phrase(part)) is not { } cost) return null;
            costs.Add(cost);
        }

        var targets = new List<TargetSpec>();
        Affected who;
        if (parts[2] == Self)
        {
            if (!IsPrintedReference(reading.Self)) return null;
            who = new Affected.ThisObject(reading.Self);
        }
        else if (session.Read<TargetSpec>(NodeKind.Filter, new Phrase(parts[2])) is { Max: 1 } target)
        {
            who = new Affected.Target(0);
            targets.Add(target);
        }
        else
        {
            return null;
        }

        EffectDef? effect = parts[0] switch
        {
            Pump => parts[3].Split('/') is [var power, var toughness]
                ? EffectPhrases.Pump(session, new Phrase(parts[3]), who, power, toughness, DurationDef.UntilEndOfTurn)
                : null,
            Grant => session.Read<AbilityDef.Keyword>(NodeKind.Keyword, new Phrase(parts[3])) is { } keyword
                ? new EffectDef.GrantKeywords(who, Seq.Of(keyword), DurationDef.UntilEndOfTurn)
                : null,
            _ => null,
        };

        var timing = TimingDef.AnyTime;
        if (parts.Length == 5)
        {
            if (!parts[4].StartsWith(ActivationRestrictionText.Prefix, StringComparison.Ordinal) || !parts[4].EndsWith('.')
                || ActivationRestrictionText.Read(parts[4][ActivationRestrictionText.Prefix.Length..^1]) is not { } restriction)
                return null;
            timing = restriction;
        }

        if (effect is null) return null;
        var frame = new ActivatedAbilityDef(new Seq<CostDef>(costs), new Seq<TargetSpec>(targets), effect, timing);
        // The parameters are exactly the ones the frame is cited by: no second spelling stands for it.
        return Match(frame) is { } shape && shape.Parameters == reading.Parameters ? frame : null;
    }

    /// <summary>What a citation says of a frame the family reads, or null for any other frame.</summary>
    private static Shape? Match(ActivatedAbilityDef frame)
    {
        // A condition ("Activate only if ...") is no part of this shape: the line is not this family's (#6545).
        if (frame is not { Boast: false, MaxSpeed: false, ActivatedFrom: null, FlavorWord: null, SourceParagraph: null, Timing.If: null }
            || frame.Costs.Count(cost => cost is CostDef.TapPermanents) != 1
            || frame.Costs.Any(cost => cost is not (CostDef.TapPermanents or CostDef.TapSelf)
                && !(cost is CostDef.Mana mana && ManaCostFamily.IsFixedCost(mana.Cost))))
            return null;

        var renderer = Grammar.Engine.Start();
        string verb, change;
        Affected who;
        if (frame.Effect is EffectDef.ModifyPt { Power: QuantityDef.Fixed power, Toughness: QuantityDef.Fixed toughness } pump
            && pump.Duration == DurationDef.UntilEndOfTurn)
            (verb, who, change) = (Pump, pump.Who, EffectPhrases.Pair(renderer, power, toughness));
        else if (frame.Effect is EffectDef.GrantKeywords { Keywords: [{ Value: null } keyword] } grant
            && grant.Duration == DurationDef.UntilEndOfTurn && SelfKeywordGrantFamily.Keywords.Contains(keyword.Name))
            (verb, who, change) = (Grant, grant.Who, EffectPhrases.KeywordList(renderer, grant.Keywords));
        else
            return null;

        string subject;
        string? self = null;
        if (who is Affected.ThisObject { PrintedReference: { } reference } && IsPrintedReference(reference) && frame.Targets.Count == 0)
            (subject, self) = (Self, reference);
        else if (who is Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } && frame.Targets is [{ Max: 1 } target])
            subject = renderer.Render(NodeKind.Filter, target);
        else
            return null;

        var costs = string.Join(", ", frame.Costs.Select(cost => renderer.Render(NodeKind.Cost, cost)));
        var rider = ActivationRestrictionText.Print(frame.Timing);
        var parameters = $"{verb};{costs};{subject};{change}" + (rider.Length == 0 ? "" : ";" + rider);
        return new Shape(parameters, self);
    }

    private static bool IsPrintedReference(string? text) => !string.IsNullOrWhiteSpace(text)
        && text == text.Trim() && !text.Contains(SelfReference.Mark, StringComparison.Ordinal)
        && text.AsSpan().IndexOfAny("\r\n:\"\u201C\u201D;") < 0;

    /// <summary>The builder call of a frame, or null when one of its terms has no spelling in a definition.</summary>
    private static AbilitySourceCall? Write(ActivatedAbilityDef frame, string cardName)
    {
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var costs = new List<string>(frame.Costs.Count);
        foreach (var cost in frame.Costs)
        {
            if (ActivationCostSource.Write(cost, cardName, namespaces) is not { } source) return null;
            costs.Add(source);
        }

        var targets = "default";
        if (frame.Targets is [var target])
        {
            if (TargetSpecSource.TryWrite(target) is not { } source) return null;
            targets = $"Seq.Of({source})";
            namespaces.UnionWith(["Majik.Core.Targeting", "Majik.Core.Cards.Types", "Majik.Core.CardText.Families",
                .. TargetSpecSource.NamespacesOf(source)]);
        }

        if (WriteEffect(frame.Effect, cardName, namespaces) is not { } effect) return null;

        var timing = frame.Timing == TimingDef.AnyTime ? "TimingDef.AnyTime"
            : frame.Timing == TimingDef.Sorcery ? "TimingDef.Sorcery"
            : frame.Timing == TimingDef.OncePerTurn ? "TimingDef.OncePerTurn"
            : $"TimingDef.Of(ActivationWindow.{frame.Timing.Window}, ActivationLimit.{frame.Timing.Limit})";
        var call = $"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}),\n"
            + $"            {targets},\n"
            + $"            {effect}, {timing}))";
        return AbilitySourceCall.Needing(call, [.. namespaces]);
    }

    private static string? WriteEffect(EffectDef effect, string cardName, SortedSet<string> namespaces)
    {
        if (effect is EffectDef.ModifyPt { Power: QuantityDef.Fixed power, Toughness: QuantityDef.Fixed toughness } pump
            && CombatRestrictionThisTurnFamily.WriteSubject(pump.Who, cardName) is { } pumped)
        {
            namespaces.Add("Majik.Core.Layers");
            return $"new EffectDef.ModifyPt({pumped}, new QuantityDef.Fixed({DefinitionLiterals.Number(power.Value)}), "
                + $"new QuantityDef.Fixed({DefinitionLiterals.Number(toughness.Value)}), DurationDef.UntilEndOfTurn)";
        }

        return effect is EffectDef.GrantKeywords { Keywords: [var keyword] } grant
            && CombatRestrictionThisTurnFamily.WriteSubject(grant.Who, cardName) is { } granted
                ? $"EffectDef.Grant({granted}, {DefinitionLiterals.Literal(keyword.Name)})"
                : null;
    }

    /// <summary>A frame the family reads: the citation's parameters and the words for the card itself, if it is the subject.</summary>
    private readonly record struct Shape(string Parameters, string? PrintedSelf);
}
