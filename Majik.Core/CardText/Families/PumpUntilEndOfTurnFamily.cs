using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Fixed power and toughness until cleanup (CR 613.4c, 514.2). This frame reads a
/// creature's own entry with one unrestricted creature target (CR 603.6a, 603.3d, 608.2b).</summary>
public sealed class PumpUntilEndOfTurnFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "pump-until-end-of-turn";
    internal const string Enters = "enters";
    private const string When = "When ";
    private const string Join = " enters, ";
    private const string Target = "target creature";
    private const string End = UntilEndOfTurnFamily.Words + ".";

    public PumpUntilEndOfTurnFamily() : base(FamilyName, "CR 603.6a", "CR 603.3d", "CR 608.2b", "CR 613.4c", "CR 514.2")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#5991", Partitions = [Enters] };
    }

    // Keep the common binder and catalog misses out of the grammar.
    internal static bool MayRead(string text) =>
        text.Contains(Join + Target + " gets +", StringComparison.Ordinal)
        && text.Contains(End, StringComparison.Ordinal);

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
        if (!text.StartsWith(When, StringComparison.Ordinal) || !text.EndsWith(End, StringComparison.Ordinal)
            || text.Contains('\n') || !LineText.IsA(face, "Creature")) return null;
        var join = text.IndexOf(Join, StringComparison.Ordinal);
        if (join <= When.Length) return null;
        var self = text[When.Length..join];
        if (self == OwnName || !SelfReference.IsWholeReference(self, face)) return null;

        var phrase = text[(join + Join.Length)..^1];
        var session = Grammar.Engine.Start();
        if (session.Read<EffectDef.ModifyPt>(NodeKind.Effect, new Phrase(phrase)) is not
            { Power: QuantityDef.Fixed { Value: >= 0 } power, Toughness: QuantityDef.Fixed { Value: >= 0 } toughness } pump
            || pump != Pump(power.Value, toughness.Value)
            || session.Targets is not [var target] || target != TargetSpec.CreaturePermanent)
            return null;

        var reading = new LineReading(Name, FormattableString.Invariant($"{Enters};{power.Value};{toughness.Value}"), self, label);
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

    // The whole frame is compared, never a part of it: the trigger, the target and its slot, and the duration.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TriggeredAbilityDef
        {
            Effect: EffectDef.ModifyPt { Power: QuantityDef.Fixed { Value: >= 0 } power, Toughness: QuantityDef.Fixed { Value: >= 0 } toughness },
        } frame && frame == Frame(power.Value, toughness.Value)
            ? AbilitySourceCall.Needing("WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),\n"
                + $"            new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed({DefinitionLiterals.Number(power.Value)}), "
                + $"new QuantityDef.Fixed({DefinitionLiterals.Number(toughness.Value)}), DurationDef.UntilEndOfTurn),\n"
                + "            Seq.Of(TargetSpec.CreaturePermanent)))", "Majik.Core.Layers", "Majik.Core.Targeting")
            : null;

    internal static TriggeredAbilityDef? EntersFrame(LineReading reading)
    {
        if (reading.Family != FamilyName || string.IsNullOrEmpty(reading.Self)
            || reading.Parameters.Split(';') is not [Enters, var power, var toughness]
            || !CanonicalNumber(power, out var p) || !CanonicalNumber(toughness, out var t)) return null;
        return Frame(p, t);
    }

    private static bool CanonicalNumber(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
        && text == value.ToString(CultureInfo.InvariantCulture);

    internal static TriggeredAbilityDef Frame(int power, int toughness) =>
        new(new TriggerDef.EntersSelf(), Pump(power, toughness), Seq.Of(TargetSpec.CreaturePermanent));

    private static EffectDef.ModifyPt Pump(int power, int toughness) =>
        new(new Affected.Target(0), new QuantityDef.Fixed(power), new QuantityDef.Fixed(toughness), DurationDef.UntilEndOfTurn);
}
