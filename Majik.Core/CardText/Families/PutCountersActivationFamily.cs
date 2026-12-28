using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"[costs]: Put [N] +1/+1 counters on [this creature, a target, each of several targets, each permanent of a
/// group, or the creature this is attached to]." Also places fixed named counters on one announced permanent.
/// Both forms use the restrictions the activated frame reads (CR 602.1, 602.2b, 602.5b, 602.5d, 122.6). The source takes counters only while it is the same
/// object (CR 400.7); a group and an attached creature are picked as the ability resolves and are not targets (CR 608.2c),
/// and an illegal target gets nothing (CR 608.2b). Each permanent gets its counters as one placement (CR 614.16).</summary>
/// <remarks>
/// Citation: <c>costs;count;recipient</c> or <c>costs;count kind;recipient</c> for a named marker, with <c>;restriction sentence</c> where the line has one; the recipient is
/// <c>this</c> for the card itself, else its printed words. A keyword activation (adapt, outlast, level up) is not of this
/// shape and stays its own family's.
/// </remarks>
public sealed class PutCountersActivationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "put-counters-activation";
    private const string Self = "this";
    private const string Verb = ": Put ";
    private const string On = " on ";
    private const string Counter = "+1/+1 counter";

    public PutCountersActivationFamily() : base(FamilyName, "CR 602.1", "CR 602.2b", "CR 602.5b", "CR 602.5d", "CR 113.7a",
        "CR 400.7", "CR 115.1c", "CR 122.1", "CR 122.1a", "CR 122.6", "CR 608.2b", "CR 608.2c", "CR 614.16", "CR 616.1") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350972447" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [": "];

    // Keep the common binder and catalog misses out of the grammar.
    private static bool Candidate(string text) => text.Contains(": Support ", StringComparison.Ordinal)
        || text.Contains(Verb, StringComparison.Ordinal)
            && (text.Contains(Counter, StringComparison.Ordinal)
                || text.Contains(" counter", StringComparison.Ordinal) && text.Contains("target ", StringComparison.Ordinal));

    protected override LineReading? ReadPrintedLine(PrintedLine paragraph, CardEntity card, string text)
    {
        // Two faces may print one line, and a citation names no face: a card with faces is left unread.
        if (!Candidate(text) || card.Faces.Count > 0 || paragraph.Face is not null
            || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        // The activated frame hands the effect sentence over with its capital; the counter reader reads it inside a sentence.
        var frame = ActivatedFrameFamily.Read(new Phrase(paragraph.Text, card), Grammar.Engine.Start(card),
            static (effect, session) =>
            {
                var phrase = effect with { Text = SliceInfo.Lower(effect.Text) };
                return phrase.Text.Contains(Counter, StringComparison.Ordinal)
                    ? session.Read<EffectDef.PutCounters>(NodeKind.Effect, phrase)
                    : PutCountersEffectFamily.ReadActivation(phrase, session);
            });
        return frame is not null && Match(frame) is { } shape && Render(frame) == paragraph.Text
            ? new LineReading(Name, shape.Parameters, shape.PrintedSelf) : null;
    }

    private static string Render(ActivatedAbilityDef frame) =>
        ActivatedFrameFamily.Render(frame, Grammar.Engine.Start(),
            static (effect, renderer) => PutCountersEffectFamily.RenderActivation((EffectDef.PutCounters)effect, renderer));

    protected override string? PrintLine(LineReading reading) =>
        reading.Rest is null && FrameOf(reading) is { } frame ? Render(frame) : null;

    // Card records separate citations with commas, and costs and target nouns hold them.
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
        if (parts.Length is not (3 or 4)) return null;
        var amount = parts[1].Split(' ', 2);
        if (!int.TryParse(amount[0], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var count)
            || amount[0] != DefinitionLiterals.Number(count)) return null;
        var counter = amount.Length == 1 ? CounterType.PlusOnePlusOne
            : CounterWords.Of(amount[1]) is { Kind: CounterWordKind.Marker } marker ? marker.Counter : null;
        if (counter is null) return null;

        var session = Grammar.Engine.Start();
        var host = AnySource(reading.Self);
        var costs = new List<CostDef>();
        foreach (var part in parts[0].Split(", "))
        {
            if (session.Read<CostDef>(NodeKind.Cost, new Phrase(part, host)) is not { } cost) return null;
            costs.Add(cost);
        }

        EffectDef.PutCounters? put;
        var targets = new List<TargetSpec>();
        if (parts[2] == Self)
        {
            put = counter == CounterType.PlusOnePlusOne && IsPrintedReference(reading.Self)
                ? new(new Affected.ThisObject(reading.Self), CounterType.PlusOnePlusOne, count) : null;
        }
        else
        {
            put = parts[2].StartsWith(SupportCounters.Prefix, StringComparison.Ordinal)
                ? SupportCounters.Read(new Phrase(parts[2], host), session)
                : PutCountersEffectFamily.PrintCounter(counter, count, onSource: true) is { } counters
                    ? PutCountersEffectFamily.ReadActivation(new Phrase($"put {counters}{On}{parts[2]}"), session) : null;
            targets.AddRange(session.Targets);
        }

        var timing = TimingDef.AnyTime;
        if (parts.Length == 4)
        {
            if (!parts[3].StartsWith(ActivationRestrictionText.Prefix, StringComparison.Ordinal) || !parts[3].EndsWith('.')
                || ActivationRestrictionText.Read(parts[3][ActivationRestrictionText.Prefix.Length..^1], null) is not { } restriction)
                return null;
            timing = restriction;
        }

        if (put is null) return null;
        var frame = new ActivatedAbilityDef(new Seq<CostDef>(costs), new Seq<TargetSpec>(targets), put, timing);
        // The parameters are exactly the ones the frame is cited by: no second spelling stands for it.
        return Match(frame) is { } shape && shape.Parameters == reading.Parameters ? frame : null;
    }

    // A cost may name its source ("Sacrifice this creature", "Remove a +1/+1 counter from this artifact", or its name). The
    // citation keeps those words, so they are read back against a source that every such word can name.
    private static CardEntity AnySource(string? name) => new()
    {
        Name = IsPrintedReference(name) && !name!.StartsWith("this ", StringComparison.Ordinal) ? name : "Source",
        TypeLine = "Legendary Artifact Creature Enchantment Land \u2014 Aura Equipment Vehicle Spacecraft",
    };

    // The words a cost names its source by when they are its name.
    private static string? NameInCosts(Seq<CostDef> costs)
    {
        foreach (var cost in costs)
        {
            var reference = cost is CostDef.SacrificeSelf sacrifice ? sacrifice.PrintedReference
                : cost is CostDef.RemoveCounters removal ? removal.PrintedReference : null;
            if (reference is not null && !reference.StartsWith("this ", StringComparison.Ordinal)) return reference;
        }

        return null;
    }

    /// <summary>What a citation says of a frame the family reads, or null for any other frame.</summary>
    private static Shape? Match(ActivatedAbilityDef frame)
    {
        if (frame is not { Boast: false, MaxSpeed: false, ActivatedFrom: null, FlavorWord: null, SourceParagraph: null,
                CostsLess: null, Effect: EffectDef.PutCounters put }
            || frame.Costs.Any(cost => cost is CostDef.Mana mana && !ManaCostFamily.IsFixedCost(mana.Cost))
            || frame.Costs.Any(cost => cost is CostDef.PutCounters || ActivationCostRows.SacrificesSeveralOrReturns(cost)))
            return null;

        // "It" in an activation would name what a cost used, not the source.
        var self = put.Who is Affected.ThisObject { PrintedReference: { } reference }
            && reference != "it" && IsPrintedReference(reference) ? reference : null;
        var untargeted = self is not null || put.Who is Affected.Each { Distributive: true } or Affected.AttachedHost;
        var targeted = put.Who is Affected.Target { Slot: 0, JoinedSource: null }
            && frame.Targets is [{ Filter: ZoneSelector { Zone: ZoneType.Battlefield } }];
        if (!(untargeted ? frame.Targets.Count == 0 : targeted)) return null;
        var marker = CounterWords.Of(put.Counter) is { Kind: CounterWordKind.Marker } word ? word : null;
        if (put.Counter != CounterType.PlusOnePlusOne
            && (marker is null || !targeted || !PutCountersEffectFamily.IsNamedCounterTarget(frame.Targets[0]))) return null;

        var renderer = Grammar.Engine.Start();
        renderer.UseTargets([.. frame.Targets]);
        if (PutCountersEffectFamily.PrintCounter(put.Counter, put.Count, onSource: self is not null || marker is not null) is null) return null;
        var effect = PutCountersEffectFamily.RenderActivation(put, renderer);
        var recipient = put.IsSupport ? effect
            : self is null ? effect[(effect.IndexOf(On, StringComparison.Ordinal) + On.Length)..] : Self;
        var costs = string.Join(", ", frame.Costs.Select(cost => renderer.Render(NodeKind.Cost, cost)));
        var rider = ActivationRestrictionText.Print(frame.Timing, renderer);
        var amount = DefinitionLiterals.Number(put.Count) + (marker is null ? "" : " " + marker.Word);
        var parameters = $"{costs};{amount};{recipient}" + (rider.Length == 0 ? "" : ";" + rider);
        return new Shape(parameters, self ?? NameInCosts(frame.Costs));
    }

    private static bool IsPrintedReference(string? text) => !string.IsNullOrWhiteSpace(text)
        && text == text.Trim() && !text.Contains(SelfReference.Mark, StringComparison.Ordinal)
        && text.AsSpan().IndexOfAny("\r\n:\"\u201C\u201D;") < 0;

    /// <summary>The builder call of a frame, or null when one of its terms has no spelling in a definition.</summary>
    private static AbilitySourceCall? Write(ActivatedAbilityDef frame, string cardName)
    {
        if (frame.Effect is not EffectDef.PutCounters put) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var namespaces = writer.Namespaces;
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
            namespaces.Add("Majik.Core.Targeting");
            if (target != TargetSpec.CreaturePermanent)
                namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.CardText.Families",
                    .. TargetSpecSource.NamespacesOf(source)]);
        }

        if (put.SourceIn(writer) is not { } effect || WriteTiming(frame.Timing, writer) is not { } timing) return null;
        var call = $"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}),\n"
            + $"            {targets},\n"
            + $"            {effect}, {timing}))";
        return AbilitySourceCall.Needing(call, [.. namespaces]);
    }

    private static string? WriteTiming(TimingDef timing, DefinitionSourceWriter writer)
    {
        if (timing.If is not { } condition)
            return timing == TimingDef.AnyTime ? "TimingDef.AnyTime"
                : timing == TimingDef.Sorcery ? "TimingDef.Sorcery"
                : timing == TimingDef.OncePerTurn ? "TimingDef.OncePerTurn"
                : $"TimingDef.Of(ActivationWindow.{timing.Window}, ActivationLimit.{timing.Limit})";
        return writer.Condition(condition) is { } words
            ? $"TimingDef.Of(ActivationWindow.{timing.Window}, ActivationLimit.{timing.Limit}, {words}"
                + (timing.ConditionFirst ? ", conditionFirst: true)" : ")")
            : null;
    }

    /// <summary>A frame the family reads: the citation's parameters and the words for the card itself, if it is the subject.</summary>
    private readonly record struct Shape(string Parameters, string? PrintedSelf);
}
