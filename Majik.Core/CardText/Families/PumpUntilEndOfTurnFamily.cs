using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Fixed power and toughness until cleanup (CR 613.4c, 514.2): targeted entry,
/// mana-only team activations, and mana-only self activations limited to one each turn.</summary>
public sealed class PumpUntilEndOfTurnFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "pump-until-end-of-turn";
    internal const string Enters = "enters";
    internal const string Team = "team";
    internal const string LimitedSelf = "limited-self";
    private const string TeamEffect = ": Creatures you control get +";
    private const string Once = " Activate only once each turn.";
    private const string When = "When ";
    private const string Join = " enters, ";
    private const string Target = "target creature";
    private const string End = UntilEndOfTurnFamily.Words + ".";

    public PumpUntilEndOfTurnFamily() : base(FamilyName, "CR 603.6a", "CR 603.3d", "CR 608.2b", "CR 613.4c", "CR 514.2", "CR 602.2", "CR 602.5b", "CR 611.2c")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#5991", Partitions = [Enters, Team, LimitedSelf] };
    }

    // Keep the common binder and catalog misses out of the grammar.
    internal static bool MayRead(string text) =>
        text.Contains(Join + Target + " gets +", StringComparison.Ordinal)
        && text.Contains(End, StringComparison.Ordinal);

    private static bool MayActivate(string text) => text.Contains(':') && text.Contains(End, StringComparison.Ordinal)
        && (text.Contains(TeamEffect, StringComparison.Ordinal) || text.Contains(Once, StringComparison.Ordinal));

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || (!MayRead(text) && !MayActivate(text))) return null;
        var bare = LineText.Bare(text);
        var lines = PrintedLines.Of(card);
        var printed = lines.Where(line => line.Number > 0 && line.RecordText == bare).ToArray();
        if (printed.Length > 0)
        {
            var reads = printed.Select(line => ReadPrinted(line, card)).Distinct().ToArray();
            return reads.Length == 1 ? reads[0] : null;
        }
        return card.Faces.Count == 0 && LineText.HasOneFace(card)
            && !lines.Any(line => line.Parts.Any(part => part.Text == bare || part.Text == $"• {bare}"))
            ? ReadBody(bare, card) : null;
    }

    private LineReading? ReadPrinted(PrintedLine line, CardEntity card)
    {
        if (line.IsModal || line.Section.Kind != SectionKind.None) return null;
        if (line.Face is null)
            return card.Faces.Count == 0 && LineText.HasOneFace(card) ? ReadBody(line.Text, card) : null;
        if (card.Faces.Where(f => f.Name == line.Face).Take(2).ToArray() is not [var face]) return null;
        return ReadBody(line.Text, new CardEntity { Name = face.Name, TypeLine = face.TypeLine ?? "" }, face.Name);
    }

    private LineReading? ReadBody(string text, CardEntity face, string? label = null)
    {
        if (!text.StartsWith('{')) return ReadEnters(text, face, label);
        if (ReadActivation(face, text) is not { } activation) return null;
        return new LineReading(Name,
            FormattableString.Invariant($"{activation.Partition};{activation.Power};{activation.Toughness};{activation.Cost}"),
            activation.Self, label);
    }

    // The binder has already checked the paragraph's section and mode.
    internal static ActivatedAbilityDef? ReadFrame(CardEntity face, string line) => ReadActivation(face, line)?.ToFrame();

    private static Activation? ReadActivation(CardEntity face, string line)
    {
        if (!line.StartsWith('{') || !MayActivate(line) || line.Contains('\n')) return null;
        var limited = line.EndsWith(End + Once, StringComparison.Ordinal);
        if (limited && !LineText.IsA(face, "Creature")) return null;
        if (LineText.IsA(face, "Instant") || LineText.IsA(face, "Sorcery")) return null;
        var colon = line.IndexOf(':');
        if (!ManaCostFamily.IsFixedCost(line[..colon])) return null;
        var baseLine = limited ? line[..^Once.Length] : line;
        if (!baseLine.EndsWith(End, StringComparison.Ordinal)
            || Grammar.Engine.Start().Read<ActivatedAbilityDef>(NodeKind.Ability, new Phrase(baseLine, face)) is not
            { Effect: EffectDef.ModifyPt { Power: QuantityDef.Fixed { Value: >= 0 } power,
                Toughness: QuantityDef.Fixed { Value: >= 0 } toughness } pump } frame)
            return null;

        var self = (pump.Who as Affected.ThisObject)?.PrintedReference;
        if (limited ? self is null or OwnName : self is not null) return null;
        var activation = new Activation(line[..colon], self, power.Value, toughness.Value);
        return frame == activation.ToUnrestrictedFrame() && activation.Render() == line ? activation : null;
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
        string text;
        if (ActivationOf(reading) is { } activation)
            text = activation.Render();
        else if (EntersFrame(reading) is { } frame)
        {
            var renderer = Grammar.Engine.Start();
            renderer.UseTargets(frame.Targets);
            text = $"{When}{reading.Self}{Join}{renderer.Render(NodeKind.Effect, frame.Effect)}.";
        }
        else return null;
        return reading.Rest is { } label ? $"{label}: {text}" : text;
    }

    protected override string SelfOf(CardEntity? card) => "this creature";

    public override LineReading? Uncite(string citation, CardEntity? card = null)
    {
        if (card is null)
        {
            var head = $"family:{Name}(";
            if (!citation.StartsWith(head + Team + ";", StringComparison.Ordinal) || !citation.EndsWith(')')) return base.Uncite(citation);
            var team = new LineReading(Name, citation[head.Length..^1]);
            return ActivationOf(team) is null ? null : team;
        }
        var matches = PrintedLines.Of(card).Select(line => Read(card, line.RecordText))
            .OfType<LineReading>().Where(read => Cite(read) == citation).Distinct().ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        ((AbilityDef?)EntersFrame(reading) ?? ActivationOf(reading)?.ToFrame()) is { } frame ? Seq.Of(frame) : null;

    private static Activation? ActivationOf(LineReading reading)
    {
        if (reading.Family != FamilyName
            || reading.Parameters.Split(';') is not [var partition, var power, var toughness, var cost]
            || !CanonicalNumber(power, out var p) || !CanonicalNumber(toughness, out var t)
            || !ManaCostFamily.IsFixedCost(cost)) return null;
        return partition switch
        {
            Team when reading.Self is null => new Activation(cost, null, p, t),
            LimitedSelf when reading.Self is { Length: > 0 } self && self != OwnName => new Activation(cost, self, p, t),
            _ => null,
        };
    }

    internal readonly record struct Activation(string Cost, string? Self, int Power, int Toughness)
    {
        internal string Partition => Self is null ? Team : LimitedSelf;

        internal ActivatedAbilityDef ToUnrestrictedFrame() => FrameAt(TimingDef.AnyTime);

        internal ActivatedAbilityDef ToFrame() => FrameAt(Self is null ? TimingDef.AnyTime : TimingDef.OncePerTurn);

        private ActivatedAbilityDef FrameAt(TimingDef timing) => new(Seq.Of<CostDef>(new CostDef.Mana(Cost)), default,
            Self is null ? EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn(Power, Toughness)
                : new EffectDef.ModifyPt(new Affected.ThisObject(Self), new QuantityDef.Fixed(Power),
                    new QuantityDef.Fixed(Toughness), DurationDef.UntilEndOfTurn), timing);

        internal string Render() => Grammar.Engine.Start().Render(NodeKind.Ability, ToUnrestrictedFrame())
            + (Self is null ? "" : Once);

        internal static Activation? Of(ActivatedAbilityDef frame)
        {
            if (frame is not { Costs: [CostDef.Mana mana], Effect: EffectDef.ModifyPt
                { Power: QuantityDef.Fixed { Value: >= 0 } power, Toughness: QuantityDef.Fixed { Value: >= 0 } toughness } pump })
                return null;
            var self = (pump.Who as Affected.ThisObject)?.PrintedReference;
            var activation = new Activation(mana.Cost, self, power.Value, toughness.Value);
            return frame == activation.ToFrame() && ManaCostFamily.IsFixedCost(activation.Cost) ? activation : null;
        }
    }

    // The whole frame is compared, never a part of it: the trigger, the target and its slot, and the duration.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is ActivatedAbilityDef activation && Activation.Of(activation) is { } pump)
            return AbilitySourceCall.Needing(WritePumpActivation(pump, cardName), "Majik.Core.Layers");

        return ability is TriggeredAbilityDef
        {
            Effect: EffectDef.ModifyPt { Power: QuantityDef.Fixed { Value: >= 0 } power, Toughness: QuantityDef.Fixed { Value: >= 0 } toughness },
        } frame && frame == Frame(power.Value, toughness.Value)
            ? AbilitySourceCall.Needing("WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),\n"
                + $"            new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed({DefinitionLiterals.Number(power.Value)}), "
                + $"new QuantityDef.Fixed({DefinitionLiterals.Number(toughness.Value)}), DurationDef.UntilEndOfTurn),\n"
                + "            Seq.Of(TargetSpec.CreaturePermanent)))", "Majik.Core.Layers", "Majik.Core.Targeting")
            : null;
    }

    // #6145: the line of a pump activation as printed, from the leaves of the frame.
    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame ? Activation.Of(frame)?.Render() : null;

    private static string WritePumpActivation(Activation pump, string cardName)
    {
        var costs = $"static c => c.Mana({DefinitionLiterals.Literal(pump.Cost)}), static t => {{ }}";
        var amounts = $"{DefinitionLiterals.Number(pump.Power)}, {DefinitionLiterals.Number(pump.Toughness)}";
        return pump.Self is null
            ? $"Activated({costs}, EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn({amounts}))"
            : $"Activated({costs}, new EffectDef.ModifyPt({SelfSource(pump.Self, cardName)}, new QuantityDef.Fixed({DefinitionLiterals.Number(pump.Power)}), "
                + $"new QuantityDef.Fixed({DefinitionLiterals.Number(pump.Toughness)}), DurationDef.UntilEndOfTurn), TimingDef.OncePerTurn)";
    }

    private static string SelfSource(string? reference, string cardName) =>
        reference == Affected.ThisObject.ThisCreature.PrintedReference
            ? "Affected.ThisObject.ThisCreature"
            : $"new Affected.ThisObject({DefinitionLiterals.SelfReference(reference, cardName)})";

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
