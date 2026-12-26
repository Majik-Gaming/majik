using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// CR 603.6c, 603.10a, 700.4 and 121.1. A creature's own "When this creature dies, draw a card." (or "two cards", "three
/// cards"): a trigger that looks back at the creature as it left the battlefield for a graveyard (<see cref="TriggerDef.DiesSelf"/>),
/// whose controller, as it triggers, draws (CR 603.3a, 109.5). The parameter is the number of cards, 1, 2 or 3. A line on a
/// creature face of a card with several faces keeps its face in <see cref="LineReading.Rest"/>, as it is printed.
/// </summary>
/// <remarks>
/// <c>DiesSelf</c> binds the stateless <c>ThisLeavesTheBattlefield.Dies</c> condition. It looks back at the card as it left the
/// battlefield and names it by object identity, so a bot search carries a trigger that is waiting or on the stack. The older
/// <c>Triggers.OnDies(source)</c> loses such firings in a search (#6048). Save and replay rebuild the firing from commands.
/// </remarks>
public sealed class DiesDrawFamily : WholeLineFamily, IAbilitySourceWriter
{
    private static readonly Regex Shape = new(@"^When ~ dies, draw (a card|two cards|three cards)\.$", RegexOptions.CultureInvariant);
    private static readonly string[] Wordings = ["", "a card", "two cards", "three cards"];

    public DiesDrawFamily() : base("dies-draw", "CR 603.6c", "CR 700.4", "CR 603.10a", "CR 121.1")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#5972", Partitions = ["1", "more than 1"] };
    }

    private static readonly string[] Required = [" dies, draw "];

    protected override IReadOnlyList<string> RequiredWords => Required;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null) return null;
        string? face = null;
        var line = text;
        if (!LineText.HasOneFace(card))
        {
            // The line of a face, as the card's lines carry it: no section, no mode, and the face's own type.
            // It may be written as printed, or with the card's own name marked, as a render writes it.
            var printed = PrintedLines.Of(card).FirstOrDefault(p => p.Face is not null && p.Section.Kind == SectionKind.None
                && !p.IsModal && text.StartsWith(p.Face + ": ", StringComparison.Ordinal)
                && Normalised(LineText.Bare(p.Text), card) == Normalised(LineText.Bare(text[(p.Face.Length + 2)..]), card));
            if (printed is null || card.Faces.FirstOrDefault(f => f.Name == printed.Face) is not { } of
                || !LineText.BeforeDash(of.TypeLine ?? "").Contains("Creature", StringComparison.Ordinal)) return null;
            (face, line) = (of.Name, text[(of.Name.Length + 2)..]);
        }
        else if (!LineText.IsA(card, "Creature")) return null;

        return Shape.Match(Normalised(LineText.Bare(line), card)) is { Success: true } match
            ? new LineReading(Name, Cards(match.Groups[1].Value).ToString(CultureInfo.InvariantCulture), OwnName, face)
            : null;
    }

    private static int Cards(string wording) => Array.IndexOf(Wordings, wording);

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Self != OwnName || !int.TryParse(reading.Parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            || n is < 1 or > 3 || reading.Parameters != n.ToString(CultureInfo.InvariantCulture)) return null;
        var line = $"When {OwnName} dies, draw {Wordings[n]}.";
        return reading.Rest is { } face ? $"{face}: {line}" : line;
    }

    protected override string? SelfOf(CardEntity? card) => card is null ? null : OwnName;

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        var reading = base.UnciteCore(citation, card);
        if (reading is null || card is null || LineText.HasOneFace(card)) return reading;
        var matches = ReadDistinctPrintedLines(card).Where(line => line.Parameters == reading.Parameters).Distinct().ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is null ? null : Seq.Of<AbilityDef>(Ability(reading));

    // Draws of one to three cards, as the line is worded (CR 603.6c, 700.4): any other count has no line to read.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TriggeredAbilityDef
        { When: TriggerDef.DiesSelf { PrintedReference: null }, Optional: false, If: null, Word: null, Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: >= 1 and <= 3 } count }, Targets.Count: 0 }
            ? new AbilitySourceCall("WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf(), new EffectDef.Draw("
                + $"new QuantityDef.Fixed({DefinitionLiterals.Number(count.Value)}))))")
            : null;

    /// <summary>The existing triggered frame, on the stateless dies condition, with the fixed draw.</summary>
    public static TriggeredAbilityDef Ability(LineReading reading) => new(new TriggerDef.DiesSelf(),
        new EffectDef.Draw(new QuantityDef.Fixed(int.Parse(reading.Parameters, CultureInfo.InvariantCulture))));
}
