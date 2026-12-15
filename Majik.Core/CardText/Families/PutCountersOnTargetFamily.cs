using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A creature's own entry triggers a counter placement. The ability's controller chooses its targets as it goes
/// on the stack, and only legal targets are affected as it resolves (CR 603.6a, 603.3d, 608.2b).
/// Each legal target gets one placement of the full
/// amount through the counter service (CR 122.6, 614.16, 616.1).</summary>
/// <remarks>
/// Part 1 (#6120) reads a creature's own entry with one unrestricted creature target and one to five +1/+1 counters.
/// Generated definitions and printed cards use the same triggered frame. The counters go through the one counter-placement path,
/// so a replacement of counters applies and each placement is one event (CR 614.16, 616.1, 122.6).
/// <para>The <c>enters-filtered</c> partition (part 2) reads filtered and optional targets, gives a placement to each legal
/// target on its own, and reads -1/-1 counters.</para>
/// </remarks>
public sealed class PutCountersOnTargetFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "put-counters-on-target";
    internal const string Enters = "enters";
    internal const string EntersFiltered = "enters-filtered";
    private const string When = "When ";
    private const string Join = " enters, ";

    public PutCountersOnTargetFamily() : base(FamilyName, "CR 603.6a", "CR 603.3d", "CR 608.2b", "CR 122.1a", "CR 122.6", "CR 614.16")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#6120", Partitions = [Enters, EntersFiltered] };
    }

    // Keep the common binder and catalog misses out of the grammar.
    internal static bool MayRead(string text) =>
        text.Contains(Join + "put ", StringComparison.Ordinal)
        && text.Contains("target ", StringComparison.Ordinal);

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
        return card.Faces.Count == 0 && LineText.HasOneFace(card) ? ReadEnters(bare, card) : null;
    }

    private LineReading? ReadPrinted(PrintedLine line, CardEntity card)
    {
        if (line.IsModal || line.Section.Kind != SectionKind.None) return null;
        if (line.Face is null)
            return card.Faces.Count == 0 && LineText.HasOneFace(card) ? ReadEnters(line.Text, card) : null;
        var face = card.Faces.SingleOrDefault(f => f.Name == line.Face);
        return face is null ? null : ReadEnters(line.Text, new CardEntity
            { Name = face.Name, TypeLine = face.TypeLine ?? "" }, face.Name);
    }

    private LineReading? ReadEnters(string text, CardEntity face, string? label = null)
    {
        if (!text.StartsWith(When, StringComparison.Ordinal) || !text.EndsWith('.')
            || text.Contains('\n') || !LineText.IsA(face, "Creature")) return null;
        var join = text.IndexOf(Join, StringComparison.Ordinal);
        if (join <= When.Length) return null;
        // The line names the card by its name or "this creature" (CR 201.5); the mark itself is no printed word.
        var self = text[When.Length..join];
        if (self == OwnName || !SelfReference.IsWholeReference(self, face)) return null;

        var session = Grammar.Engine.Start();
        if (session.Read<EffectDef.PutCounters>(NodeKind.Effect, new Phrase(text[(join + Join.Length)..^1])) is not { } put
            || session.Targets is not [var target]
            || FrameOf(put.Counter, put.Count, target) is not { } frame || frame.Effect != put
            || PutCountersEffectFamily.NameOf(put.Counter) is not { } kind) return null;

        var parameters = string.Create(CultureInfo.InvariantCulture,
            $"{PartitionOf(put.Counter, target)};{kind};{put.Count};{session.Render(NodeKind.Filter, target)}");
        var reading = new LineReading(Name, parameters, self, label);
        var recordText = label is null ? text : $"{label}: {text}";
        return PrintLine(reading) == recordText ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (EntersFrame(reading) is not { } frame) return null;
        var renderer = Grammar.Engine.Start();
        renderer.UseTargets(frame.Targets);
        var text = $"{When}{reading.Self}{Join}{renderer.Render(NodeKind.Effect, frame.Effect)}.";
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
        EntersFrame(reading) is { } frame && TargetSpecSource.TryWrite(frame.Targets[0]) is not null
            ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef { Effect: EffectDef.PutCounters put, Targets: [var target] } frame
            || FrameOf(put.Counter, put.Count, target) != frame
            || TargetSpecSource.TryWrite(target) is not { } targetSource) return null;

        var who = target.Max > 1 ? "new Affected.Target(0, Distributive: true)" : "new Affected.Target(0)";
        var counter = put.Counter == CounterType.MinusOneMinusOne
            ? nameof(CounterType.MinusOneMinusOne) : nameof(CounterType.PlusOnePlusOne);
        var call = "WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),\n"
            + $"            new EffectDef.PutCounters({who}, CounterType.{counter}, {DefinitionLiterals.Number(put.Count)}),\n"
            + $"            Seq.Of({targetSource})))";
        return target == TargetSpec.CreaturePermanent
            ? AbilitySourceCall.Needing(call, "Majik.Core.Counters", "Majik.Core.Targeting")
            : AbilitySourceCall.Needing(call, "Majik.Core.Cards.Types", "Majik.Core.CardText.Families",
                "Majik.Core.Counters", "Majik.Core.Targeting");
    }

    internal static TriggeredAbilityDef? EntersFrame(LineReading reading)
    {
        if (reading.Family != FamilyName || string.IsNullOrEmpty(reading.Self)
            || reading.Parameters.Split(';') is not [var partition, var kind, var number, var target]
            || PutCountersEffectFamily.CounterOf(kind) is not { } counter
            || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || number != count.ToString(CultureInfo.InvariantCulture)) return null;

        var session = Grammar.Engine.Start();
        return session.Read<TargetSpec>(NodeKind.Filter, new Phrase(target)) is { } spec
            && session.Render(NodeKind.Filter, spec) == target && PartitionOf(counter, spec) == partition
            ? FrameOf(counter, count, spec) : null;
    }

    private static string PartitionOf(CounterType counter, TargetSpec spec) =>
        counter == CounterType.PlusOnePlusOne && spec == TargetSpec.CreaturePermanent ? Enters : EntersFiltered;

    private static TriggeredAbilityDef? FrameOf(CounterType counter, int count, TargetSpec target) =>
        PutCountersEffectFamily.NameOf(counter) is not null && PutCountersEffectFamily.Number(count) is not null
            ? new(new TriggerDef.EntersSelf(),
                new EffectDef.PutCounters(new Affected.Target(0, Distributive: target.Max > 1), counter, count), Seq.Of(target))
            : null;
}
