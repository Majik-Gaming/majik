using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"When this creature enters, put a +1/+1 counter on target creature.": a creature's own entry puts the counters
/// the number and the kind give on one target the ability's controller chooses as it goes on the stack, and puts them only
/// if that target is still legal as it resolves (CR 603.6a, 603.3d, 608.2b). The counters go through the one placement path,
/// all at once, so a replacement applies to them as one event (CR 122.1a, 122.6, 614.16). This frame reads a
/// <c>+1/+1</c> counter and an unrestricted creature target: another kind, another target and another trigger are other
/// partitions of the class (#6120).</summary>
public sealed class PutCountersOnTargetFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "put-counters-on-target";
    internal const string Enters = "enters";
    private const string When = "When ";
    private const string Join = " enters, ";
    private const string Target = "target creature";
    private const string Counters = " counter";

    // The target this frame reads, by its printed words; its rendering is a parameter of the citation.
    private static readonly TargetSpec Supported = TargetSpec.CreaturePermanent;

    public PutCountersOnTargetFamily() : base(FamilyName, "CR 603.6a", "CR 603.3d", "CR 608.2b", "CR 122.1a", "CR 122.6", "CR 614.16")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#6120", Partitions = [Enters] };
    }

    // Keep the common binder and catalog misses out of the grammar.
    internal static bool MayRead(string text) =>
        text.Contains(Join + "put ", StringComparison.Ordinal)
        && text.Contains(Counters, StringComparison.Ordinal)
        && text.Contains(" on " + Target, StringComparison.Ordinal);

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
            || session.Targets is not [var target] || target != Supported
            || FrameOf(put.Counter, put.Count) is not { } frame || frame.Effect != put
            || PutCountersEffectFamily.NameOf(put.Counter) is not { } kind) return null;

        var parameters = string.Create(CultureInfo.InvariantCulture,
            $"{Enters};{kind};{put.Count};{session.Render(NodeKind.Filter, target)}");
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
        EntersFrame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    // The whole frame is compared, never a part of it: the trigger, the effect and its slot, the kind, the number and the target.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TriggeredAbilityDef { Effect: EffectDef.PutCounters put } frame
        && FrameOf(put.Counter, put.Count) == frame && PutCountersEffectFamily.NameOf(put.Counter) is { } kind
            ? AbilitySourceCall.Needing("WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),\n"
                + $"            new EffectDef.PutCounters(new Affected.Target(0), {CounterSource(kind)}, {DefinitionLiterals.Number(put.Count)}),\n"
                + "            Seq.Of(TargetSpec.CreaturePermanent)))", "Majik.Core.Counters", "Majik.Core.Targeting")
            : null;

    private static string CounterSource(string kind) => kind switch
    {
        "+1/+1" => "CounterType.PlusOnePlusOne",
        _ => throw new InvalidOperationException($"{FamilyName} has no source for the kind {kind}."),
    };

    internal static TriggeredAbilityDef? EntersFrame(LineReading reading)
    {
        if (reading.Family != FamilyName || string.IsNullOrEmpty(reading.Self)
            || reading.Parameters.Split(';') is not [Enters, var kind, var number, var target]
            || PutCountersEffectFamily.CounterOf(kind) is not { } counter
            || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || number != count.ToString(CultureInfo.InvariantCulture)) return null;
        // The citation holds the target's printed words; the grammar rebuilds the target from them.
        var session = Grammar.Engine.Start();
        return session.Read<TargetSpec>(NodeKind.Filter, new Phrase(target)) == Supported
            && session.Render(NodeKind.Filter, Supported) == target ? FrameOf(counter, count) : null;
    }

    /// <summary>The frame of this family: its own entry, the counters put on one creature target (null for a number or kind
    /// the effect node does not read).</summary>
    internal static TriggeredAbilityDef? FrameOf(CounterType counter, int count) =>
        PutCountersEffectFamily.NameOf(counter) is not null && PutCountersEffectFamily.Number(count) is not null
            ? new(new TriggerDef.EntersSelf(), new EffectDef.PutCounters(new Affected.Target(0), counter, count), Seq.Of(Supported))
            : null;
}
