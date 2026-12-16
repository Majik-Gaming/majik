using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A creature's own trigger puts counters on targets: when it enters, dies, attacks, enters or dies, or enters or
/// attacks. The ability's controller chooses its targets as it goes on the stack, and only legal targets are affected as it
/// resolves (CR 603.6a, 603.6c, 603.3d, 608.2b). Each legal target gets one placement of the full amount through the counter
/// service (CR 122.6, 614.16, 616.1). An ability of two events triggers once for each (CR 603.2).</summary>
/// <remarks>
/// Part 1 (#6120) reads a creature's own entry with one unrestricted creature target and one to five +1/+1 counters.
/// Generated definitions and printed cards use the same triggered frame. The counters go through the one counter-placement path,
/// so a replacement of counters applies and each placement is one event (CR 614.16, 616.1, 122.6).
/// <para>The <c>enters-filtered</c> partition (part 2) reads filtered and optional targets, gives a placement to each legal
/// target on its own, and reads -1/-1 counters.</para>
/// <para>The <c>dies</c>, <c>attacks</c>, <c>enters-or-dies</c> and <c>enters-or-attacks</c> partitions (part 3) read the same
/// instruction after a death, a declared attack, or either of two events, and keyword counters (CR 122.1b) beside +1/+1 and
/// -1/-1. Each trigger is a record of its own (<c>DiesSelf</c>, <c>AttacksSelf</c>, <c>EntersOrDiesSelf</c>,
/// <c>EntersOrAttacksSelf</c>). The ability is its last controller's (CR 603.3a, 603.10a); a creature put onto the battlefield
/// attacking was never declared, so only its entry triggers (CR 508.4).</para>
/// </remarks>
public sealed class PutCountersOnTargetFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "put-counters-on-target";
    internal const string Enters = "enters";
    internal const string EntersFiltered = "enters-filtered";
    internal const string Dies = "dies";
    internal const string Attacks = "attacks";
    internal const string EntersOrDies = "enters-or-dies";
    internal const string EntersOrAttacks = "enters-or-attacks";

    /// <summary>One trigger the family reads: the words before the creature, the words after it, the record, and its name in
    /// a definition's source.</summary>
    private sealed record Shape(string Partition, string Prefix, string Verb, TriggerDef When, string Source)
    {
        internal string Join { get; } = $" {Verb}, ";
        internal string LeadIn { get; } = $" {Verb}, put ";
    }

    private static readonly Shape[] Shapes =
    [
        new(Enters, "When ", "enters", new TriggerDef.EntersSelf(), nameof(TriggerDef.EntersSelf)),
        new(Dies, "When ", "dies", new TriggerDef.DiesSelf(), nameof(TriggerDef.DiesSelf)),
        new(Attacks, "Whenever ", "attacks", new TriggerDef.AttacksSelf(), nameof(TriggerDef.AttacksSelf)),
        new(EntersOrDies, "When ", "enters or dies", new TriggerDef.EntersOrDiesSelf(), nameof(TriggerDef.EntersOrDiesSelf)),
        new(EntersOrAttacks, "Whenever ", "enters or attacks", new TriggerDef.EntersOrAttacksSelf(),
            nameof(TriggerDef.EntersOrAttacksSelf)),
    ];

    private const string Put = ", put ";

    public PutCountersOnTargetFamily() : base(FamilyName, "CR 603.6a", "CR 603.6c", "CR 603.2", "CR 603.3d", "CR 608.2b", "CR 122.1a",
        "CR 122.1b", "CR 122.6", "CR 614.16")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#6120",
            Partitions = [Enters, EntersFiltered, Dies, Attacks, EntersOrDies, EntersOrAttacks],
        };
    }

    // Keep the common binder and catalog misses out of the grammar.
    internal static bool MayRead(string text)
    {
        if (!text.Contains(Put, StringComparison.Ordinal) || !text.Contains("target ", StringComparison.Ordinal)) return false;
        foreach (var shape in Shapes)
            if (text.Contains(shape.LeadIn, StringComparison.Ordinal)) return true;
        return false;
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !MayRead(text)) return null;
        var bare = LineText.Bare(text);
        var printed = PrintedLines.Of(card).Where(line => line.Number > 0 && line.RecordText == bare).ToArray();
        if (printed.Length > 0)
        {
            var reads = printed.Select(line => ReadPrinted(line, card)).Distinct().ToArray();
            return reads.Length == 1 ? reads[0] : null;
        }
        return card.Faces.Count == 0 && LineText.HasOneFace(card) ? ReadTrigger(bare, card) : null;
    }

    private LineReading? ReadPrinted(PrintedLine line, CardEntity card)
    {
        if (line.IsModal || line.Section.Kind != SectionKind.None) return null;
        if (line.Face is null)
            return card.Faces.Count == 0 && LineText.HasOneFace(card) ? ReadTrigger(line.Text, card) : null;
        var face = card.Faces.SingleOrDefault(f => f.Name == line.Face);
        return face is null ? null : ReadTrigger(line.Text, new CardEntity
            { Name = face.Name, TypeLine = face.TypeLine ?? "" }, face.Name);
    }

    private LineReading? ReadTrigger(string text, CardEntity face, string? label = null)
    {
        if (!text.EndsWith('.') || text.Contains('\n') || !LineText.IsA(face, "Creature")) return null;
        foreach (var shape in Shapes)
        {
            if (!text.StartsWith(shape.Prefix, StringComparison.Ordinal)) continue;
            var join = text.IndexOf(shape.Join, StringComparison.Ordinal);
            if (join <= shape.Prefix.Length) continue;
            // The line names the card by its name or "this creature" (CR 201.5); the mark itself is no printed word.
            var self = text[shape.Prefix.Length..join];
            if (self == OwnName || !SelfReference.IsWholeReference(self, face)) continue;

            var session = Grammar.Engine.Start();
            if (session.Read<EffectDef.PutCounters>(NodeKind.Effect, new Phrase(text[(join + shape.Join.Length)..^1])) is not { } put
                || session.Targets is not [var target]
                || FrameOf(shape, put.Counter, put.Count, target) is not { } frame || frame.Effect != put
                || PutCountersEffectFamily.NameOf(put.Counter) is not { } kind) continue;

            var parameters = string.Create(CultureInfo.InvariantCulture,
                $"{PartitionOf(shape, put.Counter, target)};{kind};{put.Count};{session.Render(NodeKind.Filter, target)}");
            var reading = new LineReading(Name, parameters, self, label);
            var recordText = label is null ? text : $"{label}: {text}";
            return PrintLine(reading) == recordText ? reading : null;
        }
        return null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (Frame(reading) is not { } frame || ShapeOf(reading) is not { } shape) return null;
        var renderer = Grammar.Engine.Start();
        renderer.UseTargets(frame.Targets);
        var text = $"{shape.Prefix}{reading.Self}{shape.Join}{renderer.Render(NodeKind.Effect, frame.Effect)}.";
        return reading.Rest is { } label ? $"{label}: {text}" : text;
    }

    protected override string SelfOf(CardEntity? card) => "this creature";

    public override LineReading? Uncite(string citation, CardEntity? card = null)
    {
        if (card is null) return base.Uncite(citation);
        var matches = PrintedLines.Of(card).Select(line => Read(card, line.RecordText))
            .OfType<LineReading>().Where(read => Cite(read) == citation).Distinct().ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame && TargetSpecSource.TryWrite(frame.Targets[0]) is not null
            ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef { Effect: EffectDef.PutCounters put, Targets: [var target] } frame
            || Shapes.FirstOrDefault(shape => shape.When == frame.When) is not { } shape
            || FrameOf(shape, put.Counter, put.Count, target) != frame
            || TargetSpecSource.TryWrite(target) is not { } targetSource) return null;

        var who = target.Max > 1 ? "new Affected.Target(0, Distributive: true)" : "new Affected.Target(0)";
        var counter = put.Counter == CounterType.PlusOnePlusOne ? "CounterType." + nameof(CounterType.PlusOnePlusOne)
            : put.Counter == CounterType.MinusOneMinusOne ? "CounterType." + nameof(CounterType.MinusOneMinusOne)
            : "CounterType." + string.Concat(put.Counter.Name.Split(' ').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        var call = $"WithAbility(new TriggeredAbilityDef(new TriggerDef.{shape.Source}(),\n"
            + $"            new EffectDef.PutCounters({who}, {counter}, {DefinitionLiterals.Number(put.Count)}),\n"
            + $"            Seq.Of({targetSource})))";
        return target == TargetSpec.CreaturePermanent
            ? AbilitySourceCall.Needing(call, "Majik.Core.Counters", "Majik.Core.Targeting")
            : AbilitySourceCall.Needing(call, ["Majik.Core.Cards.Types", "Majik.Core.CardText.Families",
                "Majik.Core.Counters", "Majik.Core.Targeting", .. TargetSpecSource.NamespacesOf(targetSource)]);
    }

    /// <summary>The frame a reading stands for, whatever its trigger.</summary>
    internal static TriggeredAbilityDef? Frame(LineReading reading)
    {
        if (reading.Family != FamilyName || string.IsNullOrEmpty(reading.Self) || ShapeOf(reading) is not { } shape
            || reading.Parameters.Split(';') is not [var partition, var kind, var number, var target]
            || PutCountersEffectFamily.CounterOf(kind) is not { } counter
            || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || number != count.ToString(CultureInfo.InvariantCulture)) return null;

        var session = Grammar.Engine.Start();
        return session.Read<TargetSpec>(NodeKind.Filter, new Phrase(target)) is { } spec
            && session.Render(NodeKind.Filter, spec) == target && PartitionOf(shape, counter, spec) == partition
            ? FrameOf(shape, counter, count, spec) : null;
    }

    private static Shape? ShapeOf(LineReading reading)
    {
        var end = reading.Parameters.IndexOf(';');
        if (end <= 0) return null;
        var partition = reading.Parameters[..end];
        return Shapes.FirstOrDefault(shape => shape.Partition == partition || shape.Partition == Enters && partition == EntersFiltered);
    }

    /// <summary>A line that enters is plain when it puts +1/+1 counters on any creature, filtered otherwise; each other
    /// trigger is a partition of its own, whatever the counters and the targets.</summary>
    private static string PartitionOf(Shape shape, CounterType counter, TargetSpec spec) =>
        shape.Partition != Enters || counter == CounterType.PlusOnePlusOne && spec == TargetSpec.CreaturePermanent
            ? shape.Partition : EntersFiltered;

    private static TriggeredAbilityDef? FrameOf(Shape shape, CounterType counter, int count, TargetSpec target) =>
        PutCountersEffectFamily.NameOf(counter) is { } kind && PutCountersEffectFamily.Number(count, kind) is not null
            ? new(shape.When,
                new EffectDef.PutCounters(new Affected.Target(0, Distributive: target.Max > 1), counter, count), Seq.Of(target))
            : null;
}
