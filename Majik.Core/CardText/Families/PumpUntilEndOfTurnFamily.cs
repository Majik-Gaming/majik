using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Fixed power and toughness until cleanup (CR 613.4c, 514.2): targeted entry,
/// mana-only team, limited self, unrestricted fixed self, and targeted activations, and fixed team or targeted spells with one keyword.</summary>
/// <remarks>
/// The creature's own entry reads one unrestricted creature target and fixed nonnegative power and toughness changes (#5991).
/// Generated definitions and printed cards use the same triggered frame. The controller chooses the target as the ability goes
/// on the stack, and the shared power and toughness effect applies only if that target is still legal (CR 603.3d, 608.2b,
/// 613.4c). Other printed lines of the card need their own evidence.
/// An unrestricted self activation has one fixed mana cost and increases its own power, toughness, or both by fixed amounts
/// (CR 602.2, 400.7, 611.2c). It is read on a single-face creature outside conditional sections.
/// </remarks>
public sealed partial class PumpUntilEndOfTurnFamily : WholeLineFamily, IAbilitySourceWriter, ISpellParagraph
{
    public const string FamilyName = "pump-until-end-of-turn";
    internal const string Enters = "enters";
    internal const string Team = "team";
    internal const string LimitedSelf = "limited-self";
    internal const string FixedSelfPower = "fixed-self-power";
    internal const string FixedSelfToughness = "fixed-self-toughness";
    private const string TeamEffect = ": Creatures you control get +";
    private const string When = "When ";
    private const string Join = " enters, ";
    private const string Target = "target creature";
    private const string End = UntilEndOfTurnFamily.Words + ".";

    public PumpUntilEndOfTurnFamily() : base(FamilyName, "CR 603.6a", "CR 603.3d", "CR 608.2b", "CR 613.4c", "CR 514.2", "CR 602.2", "CR 602.5b", "CR 611.2c")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#5991",
            Partitions = [Enters, Team, LimitedSelf, FixedSelfPower, FixedSelfToughness, ActivatedOtherTrample,
                SpellTeam, SpellTrample, SpellFirstStrike, SpellGrant],
            Exclusions =
            [
                new(Scenario.Replacement, "CR 611.1, 613.1f, 613.4c, 614.1: The pump and keyword grant change characteristics continuously.", ActivatedOtherTrample),
            ],
        };
    }

    protected override bool ReadsInsetFaces => true;
    internal override bool ReadsOrdinarySplitSpells => true;

    // Keep the common binder and catalog misses out of the grammar.
    internal static bool MayRead(string text) =>
        text.Contains(Join + Target + " gets +", StringComparison.Ordinal)
        && text.Contains(End, StringComparison.Ordinal);

    private static bool MayActivate(string text) => text.Contains(':') && text.Contains(End, StringComparison.Ordinal)
        && (text.Contains(TeamEffect, StringComparison.Ordinal) || ActivationRestrictionText.IsRestricted(text)
            || text.Contains(" gets +", StringComparison.Ordinal) && text.EndsWith(End, StringComparison.Ordinal));

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text) =>
        (MayRead(text) || MayActivate(text) || MayActivateOtherTrample(text) || MaySpell(text))
            && LineText.FaceEntity(card, line.Face) is { } face
            ? ReadBody(line.Text, face, line.Face)
            : null;

    private LineReading? ReadBody(string text, CardEntity face, string? label = null)
    {
        if (LineText.IsA(face, "Instant") || LineText.IsA(face, "Sorcery")) return ReadSpell(text, label);
        if (!text.StartsWith('{')) return ReadEnters(text, face, label);
        if (ReadOtherTrample(face, text) is { } other) return new LineReading(Name, other.Parameters, Rest: label);
        if (ReadActivation(face, text) is not { } activation
            || (IsUnrestrictedSelf(activation.Partition) && label is not null))
            return null;
        return new LineReading(Name,
            FormattableString.Invariant($"{activation.Partition};{activation.Power};{activation.Toughness};{activation.Cost}"),
            activation.Self, label);
    }

    // CR 113.2c: only a verified, ordinary occurrence can supply the card's own activation.
    internal static ActivatedAbilityDef? ReadFrame(CardEntity face, PrintedLine line) =>
        LineText.IsUnconditional(line) && PrintedLines.Contains(face, line)
            ? ReadActivation(face, line.Text)?.ToFrame() ?? ReadOtherTrample(face, line.Text)?.ToFrame()
            : null;

    private static Activation? ReadActivation(CardEntity face, string line)
    {
        if (!line.StartsWith('{') || !MayActivate(line) || line.Contains('\n')) return null;
        if (LineText.IsA(face, "Instant") || LineText.IsA(face, "Sorcery")) return null;
        var colon = line.IndexOf(':');
        if (!ManaCostFamily.IsFixedCost(line[..colon])) return null;
        if (Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(line, face, out _) is not { } frame
            || Activation.Of(frame) is not { } activation)
            return null;

        var self = activation.Self;
        if (self is not null && (self == OwnName || !LineText.IsA(face, "Creature"))) return null;
        if (IsUnrestrictedSelf(activation.Partition)
            && (face.Faces.Count != 0 || !LineText.HasOneFace(face) || face.Layout is not (null or "normal"))) return null;
        return activation.Render() == line ? activation : null;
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
        if (SpellPump.From(reading) is { } spell) text = spell.Render();
        else if (OtherTrampleActivation.From(reading) is { } other) text = other.Render();
        else if (ActivationOf(reading) is { } activation)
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

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (card is null)
        {
            var head = $"family:{Name}(";
            if (!citation.StartsWith(head, StringComparison.Ordinal) || !citation.EndsWith(')')) return null;
            var team = new LineReading(Name, citation[head.Length..^1]);
            return ActivationOf(team) is not null || OtherTrampleActivation.From(team) is not null
                || SpellPump.From(team) is not null ? team : base.UnciteCore(citation);
        }
        var matches = ReadDistinctPrintedLines(card).Where(read => Cite(read) == citation).Distinct().ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        ((AbilityDef?)EntersFrame(reading) ?? ActivationOf(reading)?.ToFrame() ?? OtherTrampleActivation.From(reading)?.ToFrame())
            is { } frame ? Seq.Of(frame) : null;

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
            FixedSelfPower or FixedSelfToughness when reading.Rest is null && reading.Self is { Length: > 0 } self && self != OwnName
                && (partition == FixedSelfPower ? p > 0 && t == 0 : t > 0)
                => new Activation(cost, self, p, t, Limited: false),
            _ => null,
        };
    }

    internal static bool IsUnrestrictedSelf(string partition) => partition is FixedSelfPower or FixedSelfToughness;

    internal readonly record struct Activation(string Cost, string? Self, int Power, int Toughness, bool Limited = true)
    {
        internal string Partition => Self is null ? Team : Limited ? LimitedSelf : Toughness == 0 ? FixedSelfPower : FixedSelfToughness;

        internal ActivatedAbilityDef ToFrame() => new(Seq.Of<CostDef>(new CostDef.Mana(Cost)), default,
            Self is null ? EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn(Power, Toughness)
                : SelfPump(Self, Power, Toughness), Self is not null && Limited ? TimingDef.OncePerTurn : TimingDef.AnyTime);

        internal string Render() => Grammar.Engine.Start().Render(NodeKind.Ability, ToFrame());

        internal static Activation? Of(ActivatedAbilityDef frame)
        {
            if (frame is not { Costs: [CostDef.Mana mana], Effect: EffectDef.ModifyPt
                { Power: QuantityDef.Fixed { Value: >= 0 } power, Toughness: QuantityDef.Fixed { Value: >= 0 } toughness } pump })
                return null;
            var self = (pump.Who as Affected.ThisObject)?.PrintedReference;
            var limited = frame.Timing == TimingDef.OncePerTurn;
            if (self is not null && !limited && (power.Value == 0 && toughness.Value == 0 || frame.Timing != TimingDef.AnyTime))
                return null;
            var activation = new Activation(mana.Cost, self, power.Value, toughness.Value, limited);
            return frame == activation.ToFrame() && ManaCostFamily.IsFixedCost(activation.Cost) ? activation : null;
        }
    }

    // The whole frame is compared, never a part of it: the trigger, the target and its slot, and the duration.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is ActivatedAbilityDef activation)
        {
            if (Activation.Of(activation) is { } pump)
                return AbilitySourceCall.Needing(WritePumpActivation(pump, cardName), "Majik.Core.Layers");
            return OtherTrampleActivation.From(activation) is { } other
                ? WriteOtherTrample(activation, other, cardName) : null;
        }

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
        ability is ActivatedAbilityDef frame
            ? Activation.Of(frame)?.Render() ?? OtherTrampleActivation.From(frame)?.Render()
            : null;

    private static string WritePumpActivation(Activation pump, string cardName)
    {
        if (pump.Self is { } self)
            return WriteSelfPumpActivation(pump.Cost, self, pump.Power, pump.Toughness, cardName, pump.Limited);
        var amounts = $"{DefinitionLiterals.Number(pump.Power)}, {DefinitionLiterals.Number(pump.Toughness)}";
        return $"Activated({ManaAndNoTargets(pump.Cost)}, EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn({amounts}))";
    }

    /// <summary>The C# of a token's own unrestricted pump activation, as an expression (CR 111.3).</summary>
    internal static string? TokenActivationSource(ActivatedAbilityDef frame, DefinitionSourceWriter writer)
    {
        if (Activation.Of(frame) is not { Limited: false, Self: { } self } pump) return null;
        writer.Namespaces.UnionWith(["Majik.Core.Layers", "Majik.Core.Definitions"]);
        return $"new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana({DefinitionLiterals.Literal(pump.Cost)})), default,\n"
            + $"                new EffectDef.ModifyPt(new Affected.ThisObject({DefinitionLiterals.Literal(self)}), "
            + $"new QuantityDef.Fixed({DefinitionLiterals.Number(pump.Power)}), new QuantityDef.Fixed({DefinitionLiterals.Number(pump.Toughness)}), "
            + "DurationDef.UntilEndOfTurn), TimingDef.AnyTime)";
    }

    internal static EffectDef.ModifyPt SelfPump(string self, int power, int toughness) =>
        new(new Affected.ThisObject(self), new QuantityDef.Fixed(power), new QuantityDef.Fixed(toughness), DurationDef.UntilEndOfTurn);

    internal static string WriteSelfPumpActivation(string cost, string self, int power, int toughness, string cardName, bool limited = false)
    {
        var timing = limited ? ", TimingDef.OncePerTurn" : "";
        return $"Activated({ManaAndNoTargets(cost)}, new EffectDef.ModifyPt({SelfSource(self, cardName)}, "
            + $"new QuantityDef.Fixed({DefinitionLiterals.Number(power)}), new QuantityDef.Fixed({DefinitionLiterals.Number(toughness)}), "
            + $"DurationDef.UntilEndOfTurn){timing})";
    }

    private static string ManaAndNoTargets(string cost) =>
        $"static c => c.Mana({DefinitionLiterals.Literal(cost)}), static t => {{ }}";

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
