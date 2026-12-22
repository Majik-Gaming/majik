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
    internal static bool MayRead(string text) =>
        text.Contains(Put, StringComparison.Ordinal) && text.Contains("target ", StringComparison.Ordinal)
        && text.Contains("When", StringComparison.Ordinal)
        && (text.Contains("enters", StringComparison.Ordinal) || text.Contains("dies", StringComparison.Ordinal)
            || text.Contains("attacks", StringComparison.Ordinal));

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text)
    {
        if (!MayRead(text)) return null;
        if (line.Face is null)
            return card.Faces.Count == 0 && LineText.HasOneFace(card) ? ReadTrigger(line.Text, card) : null;
        var face = card.Faces.SingleOrDefault(f => f.Name == line.Face);
        return face is null ? null : ReadTrigger(line.Text, new CardEntity
            { Name = face.Name, TypeLine = face.TypeLine ?? "" }, face.Name);
    }

    private LineReading? ReadTrigger(string text, CardEntity face, string? label = null)
    {
        if (!text.EndsWith('.') || text.Contains('\n') || !LineText.IsA(face, "Creature")) return null;
        var join = text.IndexOf(Put, StringComparison.Ordinal);
        if (join <= 0) return null;
        // The trigger phrase is the grammar's (one family for each record); a creature's own five are this family's.
        var head = Grammar.Engine.Start(face).Read<TriggerDef>(NodeKind.Trigger, new Phrase(text[..join], face));
        if (head is null || Own(head) is not var (partition, when, self)) return null;

        var session = Grammar.Engine.Start();
        if (session.Read<EffectDef.PutCounters>(NodeKind.Effect, new Phrase(text[(join + 2)..^1])) is not { } put
            || session.Targets is not [var target]
            // These partitions have no proof of "an opponent controls": they stay closed to it, wherever the words stand in
            // the phrase, and line.triggered reads the line (Project item 350776190).
            || target.Filter is ZoneSelector { Filter: var filter } && NamesAnOpponent(filter)
            || FrameOf(when, put.Counter, put.Count, target) is not { } frame || frame.Effect != put
            || PutCountersEffectFamily.NameOf(put.Counter) is not { } kind) return null;

        var parameters = string.Create(CultureInfo.InvariantCulture,
            $"{PartitionOf(partition, put.Counter, target)};{kind};{put.Count};{session.Render(NodeKind.Filter, target)}");
        var reading = new LineReading(Name, parameters, self, label);
        var recordText = label is null ? text : $"{label}: {text}";
        return PrintLine(reading) == recordText ? reading : null;
    }

    private static bool NamesAnOpponent(ObjectFilter filter) => filter switch
    {
        ObjectFilter.ControlledByAnOpponent => true,
        ObjectFilter.And(var a, var b) => NamesAnOpponent(a) || NamesAnOpponent(b),
        ObjectFilter.Or(var a, var b) => NamesAnOpponent(a) || NamesAnOpponent(b),
        ObjectFilter.Not(var a) => NamesAnOpponent(a),
        _ => false,
    };

    // The five triggers of a creature's own: the partition, the record a definition holds (the words that name the
    // creature are the reading's, not the frame's) and those words.
    private static (string Partition, TriggerDef When, string Self)? Own(TriggerDef when) => when switch
    {
        TriggerDef.EntersSelf { PrintedReference: { } self } => (Enters, new TriggerDef.EntersSelf(), self),
        TriggerDef.DiesSelf { PrintedReference: { } self } => (Dies, new TriggerDef.DiesSelf(), self),
        TriggerDef.AttacksSelf { While: null, PrintedReference: { } self } => (Attacks, new TriggerDef.AttacksSelf(), self),
        TriggerDef.EntersOrDiesSelf { PrintedReference: { } self } => (EntersOrDies, new TriggerDef.EntersOrDiesSelf(), self),
        TriggerDef.EntersOrAttacksSelf { PrintedReference: { } self } =>
            (EntersOrAttacks, new TriggerDef.EntersOrAttacksSelf(), self),
        _ => null,
    };

    private static TriggerDef? Named(string partition, string self) => partition switch
    {
        Enters or EntersFiltered => new TriggerDef.EntersSelf(self),
        Dies => new TriggerDef.DiesSelf(self),
        Attacks => new TriggerDef.AttacksSelf(self),
        EntersOrDies => new TriggerDef.EntersOrDiesSelf(self),
        EntersOrAttacks => new TriggerDef.EntersOrAttacksSelf(self),
        _ => null,
    };

    protected override string? PrintLine(LineReading reading)
    {
        if (Frame(reading) is not { } frame
            || Named(reading.Parameters[..reading.Parameters.IndexOf(';')], reading.Self!) is not { } when) return null;
        var renderer = Grammar.Engine.Start();
        renderer.UseTargets(frame.Targets);
        var text = $"{renderer.Render(NodeKind.Trigger, when)}, {renderer.Render(NodeKind.Effect, frame.Effect)}.";
        return reading.Rest is { } label ? $"{label}: {text}" : text;
    }

    protected override string SelfOf(CardEntity? card) => "this creature";

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (card is null) return base.UnciteCore(citation);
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
            || Own(Spelled(frame.When)) is not var (_, when, _) || when != frame.When
            || FrameOf(when, put.Counter, put.Count, target) != frame
            || TargetSpecSource.TryWrite(target) is not { } targetSource) return null;

        var who = target.Max > 1 ? "new Affected.Target(0, Distributive: true)" : "new Affected.Target(0)";
        var counter = PutCountersEffectFamily.SourceOf(put.Counter);
        var call = $"WithAbility(new TriggeredAbilityDef(new TriggerDef.{when.GetType().Name}(),\n"
            + $"            new EffectDef.PutCounters({who}, {counter}, {DefinitionLiterals.Number(put.Count)}),\n"
            + $"            Seq.Of({targetSource})))";
        return target == TargetSpec.CreaturePermanent
            ? AbilitySourceCall.Needing(call, "Majik.Core.Counters", "Majik.Core.Targeting")
            : AbilitySourceCall.Needing(call, ["Majik.Core.Cards.Types", "Majik.Core.CardText.Families",
                "Majik.Core.Counters", "Majik.Core.Targeting", .. TargetSpecSource.NamespacesOf(targetSource)]);
    }

    // A definition's trigger with any words for the creature, to ask which of the five it is.
    private static TriggerDef Spelled(TriggerDef when) => when switch
    {
        TriggerDef.EntersSelf => new TriggerDef.EntersSelf(OwnName),
        TriggerDef.DiesSelf => new TriggerDef.DiesSelf(OwnName),
        TriggerDef.AttacksSelf { While: null } => new TriggerDef.AttacksSelf(OwnName),
        TriggerDef.EntersOrDiesSelf => new TriggerDef.EntersOrDiesSelf(OwnName),
        TriggerDef.EntersOrAttacksSelf => new TriggerDef.EntersOrAttacksSelf(OwnName),
        _ => when,
    };

    /// <summary>The frame a reading stands for, whatever its trigger.</summary>
    internal static TriggeredAbilityDef? Frame(LineReading reading)
    {
        if (reading.Family != FamilyName || string.IsNullOrEmpty(reading.Self)
            || reading.Parameters.Split(';') is not [var partition, var kind, var number, var target]
            || Named(partition, reading.Self) is not { } named || Own(named) is not var (own, when, _)
            || PutCountersEffectFamily.CounterOf(kind) is not { } counter
            || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || number != count.ToString(CultureInfo.InvariantCulture)) return null;

        var session = Grammar.Engine.Start();
        return session.Read<TargetSpec>(NodeKind.Filter, new Phrase(target)) is { } spec
            && session.Render(NodeKind.Filter, spec) == target && PartitionOf(own, counter, spec) == partition
            ? FrameOf(when, counter, count, spec) : null;
    }

    /// <summary>A line that enters is plain when it puts +1/+1 counters on any creature, filtered otherwise; each other
    /// trigger is a partition of its own, whatever the counters and the targets.</summary>
    private static string PartitionOf(string partition, CounterType counter, TargetSpec spec) =>
        partition != Enters || counter == CounterType.PlusOnePlusOne && spec == TargetSpec.CreaturePermanent
            ? partition : EntersFiltered;

    private static TriggeredAbilityDef? FrameOf(TriggerDef when, CounterType counter, int count, TargetSpec target) =>
        PutCountersEffectFamily.NameOf(counter) is { } kind && PutCountersEffectFamily.Number(count, kind) is not null
            ? new(when,
                new EffectDef.PutCounters(new Affected.Target(0, Distributive: target.Max > 1), counter, count), Seq.Of(target))
            : null;
}
