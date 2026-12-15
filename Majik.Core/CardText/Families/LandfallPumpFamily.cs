using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A creature card's whole line "Landfall — Whenever a land you control enters, this creature gets +P/+T until end of turn."
/// (CR 603.6a, 603.2c): the label is printed data only (CR 207.2c), the land is any land that enters under the controller's
/// control (CR 109.5), and the bonus is two fixed positive-sign numbers that go to the object that triggered, in layer 7c, and
/// end in cleanup (CR 611.2c, 613.4c, 514.2). P is at least 1 and T at least 0, both printed as plain decimals. A line with
/// an optional suffix, an X, counters, a grant, a condition, a target, another recipient or another sentence is not this
/// family's, and neither is a line on a card that is not a creature. The parameters are <c>P;T</c>.
/// <para>The creature front of a modal double-faced card prints the same line (CR 712.1): its parameters are
/// <c>front;P;T</c>, and only the front's line is read, never the back's. The back face prints no creature.</para>
/// </summary>
public sealed class LandfallPumpFamily : WholeLineFamily, IAbilitySourceWriter
{
    /// <summary>The partition of a bonus that leaves toughness alone (+P/+0).</summary>
    public const string PowerOnly = "power only";

    /// <summary>The partition of a bonus that raises power and toughness.</summary>
    public const string PowerAndToughness = "power and toughness";

    /// <summary>The first word of a parameter list that names the front of a modal double-faced card.</summary>
    public const string Front = "front";

    private const string Modal = "modal_dfc";

    // Anything in front of this is a face's name or nothing; checked before the line is normalised.
    private const string Label = "Landfall — Whenever a land you control enters, ";

    private static readonly Regex Shape = new(
        @"^(?<face>~: )?Landfall — Whenever a land you control enters, ~ gets \+(?<p>[1-9][0-9]{0,8})/\+(?<t>0|[1-9][0-9]{0,8}) until end of turn\.\z",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);

    private static readonly Regex Digits = new(@"^(?:0|[1-9][0-9]{0,8})\z", RegexOptions.CultureInvariant);

    public LandfallPumpFamily() : base("landfall-pump", "CR 603.6a", "CR 603.2c", "CR 109.5", "CR 207.2c", "CR 611.2c",
        "CR 613.4c", "CR 514.2", "CR 712.1") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5962",
        DependsOn = ["Majik-Gaming/majik#5964"],
        Form = ProofForm.Scenarios,
        Partitions = [PowerOnly, PowerAndToughness],
    };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        // The label is the cheap test: almost no printed line has it, so nothing else is done for the rest.
        if (card is null || !text.Contains(Label, StringComparison.Ordinal)) return null;
        var front = !LineText.HasOneFace(card);
        // The face is judged on the printed text, before a name in it is marked: the back face's line is never the front's.
        if (front)
        {
            if (card.Layout != Modal || card.Faces.Count != 2 || card.Name.Length == 0) return null;
            var face = card.Faces[0];
            // The round-trip guard expands the mark to the joined name. Only the front's own
            // names and types can identify it here (CR 712.8), including in the effect.
            text = text.Replace(card.Name, OwnName, StringComparison.Ordinal);
            if (!text.StartsWith(face.Name + ": ", StringComparison.Ordinal)
                && !text.StartsWith(OwnName + ": ", StringComparison.Ordinal)) return null;
            card = new CardEntity { Name = face.Name, TypeLine = face.TypeLine ?? "" };
        }
        if (!LineText.IsA(card, "Creature")) return null;
        if (Shape.Match(Normalised(LineText.Bare(text), card)) is not { Success: true } match
            || match.Groups["face"].Success != front)
            return null;
        var bonus = $"{match.Groups["p"].Value};{match.Groups["t"].Value}";
        return new LineReading(Name, front ? $"{Front};{bonus}" : bonus, OwnName);
    }

    public override LineReading? Uncite(string citation, CardEntity? card = null)
    {
        var reading = base.Uncite(citation, card);
        return reading is not null && card is not null && ReadLine(PrintLine(reading)!, card) == reading ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Bonus(reading) is var (front, power, toughness)
            ? $"{(front ? OwnName + ": " : "")}Landfall — Whenever a land you control enters, {OwnName} gets +{power}/+{toughness} until end of turn."
            : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null : OwnName;

    /// <summary>The one triggered ability the line stands for: a self-pump with no target (CR 603.3d).</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Bonus(reading) is var (_, power, toughness)
            ? Seq.Of<AbilityDef>(Ability(power, toughness))
            : null;

    // The whole frame is compared: the trigger, the self reference (no printed reference), the duration and no target.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TriggeredAbilityDef
        {
            When: TriggerDef.LandEntersUnderYourControl,
            Effect: EffectDef.ModifyPt { Who: Affected.ThisObject { PrintedReference: null }, Duration: var duration,
                Power: QuantityDef.Fixed power, Toughness: QuantityDef.Fixed toughness },
            Targets.Count: 0,
        } frame && duration == DurationDef.UntilEndOfTurn && frame == Ability(power.Value, toughness.Value)
            ? new AbilitySourceCall("WithAbility(new TriggeredAbilityDef(new TriggerDef.LandEntersUnderYourControl(), EffectDef.Pump(new Affected.ThisObject(), "
                + $"new QuantityDef.Fixed({DefinitionLiterals.Number(power.Value)}), new QuantityDef.Fixed({DefinitionLiterals.Number(toughness.Value)}))))")
            : null;

    /// <summary>The definition of "Landfall — Whenever a land you control enters, this creature gets +power/+toughness until end of
    /// turn": the object that triggered gets the bonus (CR 400.7, 611.2c).</summary>
    public static TriggeredAbilityDef Ability(int power, int toughness) =>
        TriggeredAbilityDef.SelfPump(new TriggerDef.LandEntersUnderYourControl(), power, toughness);

    /// <summary>The partition of a reading of this family: whether it raises toughness.</summary>
    public static string PartitionOf(LineReading reading) =>
        Bonus(reading) is var (_, _, toughness) && toughness == "0" ? PowerOnly : PowerAndToughness;

    // The bonus a reading carries, as the digits its citation holds; null when it carries something else.
    private static (bool Front, string Power, string Toughness)? Bonus(LineReading reading)
    {
        if (reading.Self != OwnName || reading.Rest is not null) return null;
        var parts = reading.Parameters.Split(';');
        var front = parts.Length == 3 && parts[0] == Front;
        if (!front && parts.Length != 2) return null;
        var (power, toughness) = front ? (parts[1], parts[2]) : (parts[0], parts[1]);
        return power != "0" && Digits.IsMatch(power) && Digits.IsMatch(toughness) ? (front, power, toughness) : null;
    }

    private static TriggeredAbilityDef Ability(string power, string toughness) =>
        Ability(int.Parse(power, NumberStyles.None, CultureInfo.InvariantCulture),
            int.Parse(toughness, NumberStyles.None, CultureInfo.InvariantCulture));
}
