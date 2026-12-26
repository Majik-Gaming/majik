using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// "{cost}: Regenerate this creature." (CR 602.1, 701.19a, 614.8): a mana cost, and the card itself by its kind or by its
/// name. The parameter is the cost as printed ("{1}{B/G}"), and <see cref="LineReading.Self"/> what the line calls the card.
/// A line of a section (a level band, CR 711) is conditional and is not read. The card built from its text binds the line
/// through the activated frame (<c>OracleActivatedAbilityBinder.BindPrinted</c>).
/// </summary>
/// <remarks>
/// The activation is mana only and gives its source a regeneration shield (CR 602.2, 701.19a). The generated frame and the
/// frame built from the text both identify the source by its current object identity (CR 400.7).
/// </remarks>
public sealed partial class RegenerateSelfFamily : WholeLineFamily, IAbilitySourceWriter
{
    /// <summary>The partition of a cost of generic and coloured symbols only.</summary>
    public const string Plain = "plain";

    /// <summary>The partition of a cost with {S}, {C} or a hybrid symbol.</summary>
    public const string Special = "special";

    private const string Verb = ": Regenerate ";

    [GeneratedRegex(@"^(?<cost>(?:\{[^}]+\})+): Regenerate ~\.$")]
    private static partial Regex Printed();

    public RegenerateSelfFamily() : base("regenerate-self", "CR 701.19a", "CR 614.8", "CR 602.1")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#5906", Partitions = [Plain, Special] };
    }

    /// <summary>Whether this family reads <paramref name="line"/> of <paramref name="card"/>. The word test comes first: the
    /// binder asks this of every printed line with an activation.</summary>
    internal static bool IsLine(CardEntity card, string line) =>
        line.Contains(Verb, StringComparison.Ordinal) && Parse(line, card) is not null;

    private static readonly string[] Required = [Verb];

    protected override IReadOnlyList<string> RequiredWords => Required;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Parse(text, card) is { } read ? new LineReading(Name, read.Cost, read.Self, read.PrintedName) : null;

    private static (string Cost, string Self, string? PrintedName)? Parse(string text, CardEntity? card)
    {
        if (card is null) return null;
        var line = LineText.Bare(text);
        if (Printed().Match(Normalised(line, card)) is not { Success: true } m) return null;
        var cost = m.Groups["cost"].Value;
        if (!ManaCostFamily.IsCost(cost) || IsInASection(card, line)) return null;
        // Normalising writes "this creature" as the mark too: the words of the line say which it was.
        var printed = line[(line.IndexOf(Verb, StringComparison.Ordinal) + Verb.Length)..^1];
        return printed.StartsWith("this ", StringComparison.Ordinal)
            ? (cost, printed, null)
            : (cost, OwnName, printed);
    }

    // CR 711.2 — a line of a level band is only the card's while the level is in the band.
    private static bool IsInASection(CardEntity card, string line)
    {
        var printed = PrintedLines.Of(card).Where(l => l.Text == line).ToList();
        return printed.Count > 0 && printed.All(l => l.Section.Kind != SectionKind.None);
    }

    private static string? Reference(LineReading reading) => reading.Self switch
    {
        OwnName when reading.Rest is { Length: > 0 } name => name,
        { } self when reading.Rest is null && self.StartsWith("this ", StringComparison.Ordinal) => self,
        _ => null,
    };

    protected override string? PrintLine(LineReading reading) =>
        ManaCostFamily.IsCost(reading.Parameters) && Reference(reading) is { } reference
            ? $"{reading.Parameters}{Verb}{reference}."
            : null;

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        card is null ? null : ReadDistinctPrintedLines(card).FirstOrDefault(reading => Cite(reading) == citation);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && ManaCostFamily.IsCost(reading.Parameters) && Reference(reading) is { } reference
            ? Seq.Of<AbilityDef>(Frame(reading.Parameters, RegenerateEffectFamily.Self(reference)))
            : null;

    internal static ActivatedAbilityDef Frame(string mana, Affected.ThisObject self) =>
        new(Seq.Of<CostDef>(new CostDef.Mana(mana)), default, new EffectDef.Regenerate(self), TimingDef.AnyTime);

    // #6145: the grammar's line of a regeneration of the card itself for one mana cost, at any time and from anywhere.
    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef { Effect: EffectDef.Regenerate { Who: Affected.ThisObject }, Costs: [CostDef.Mana],
            Timing: var timing, ActivatedFrom: null } frame && timing == TimingDef.AnyTime
            ? Grammar.Engine.Start().Render(NodeKind.Ability, frame)
            : null;

    // One valid mana cost and the whole frame (timing, no targets); the reference is the words the line uses for the card.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef { Costs: [CostDef.Mana mana], Effect: EffectDef.Regenerate { Who: Affected.ThisObject self } } frame
            && ManaCostFamily.IsCost(mana.Cost) && frame == Frame(mana.Cost, self)
            ? new AbilitySourceCall($"Activated(static c => c.Mana({DefinitionLiterals.Literal(mana.Cost)}), static t => {{ }}, "
                + $"new EffectDef.Regenerate(new Affected.ThisObject({DefinitionLiterals.SelfReference(self.PrintedReference, cardName)})))")
            : null;
}
