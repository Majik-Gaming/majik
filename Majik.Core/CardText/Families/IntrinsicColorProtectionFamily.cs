using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText;

/// <summary>
/// A creature's line that is wholly a list of combat keywords (<see cref="CombatKeywordFamily.Keywords"/>) and
/// protections, with at least one protection (CR 702.16): "Protection from black and from red", "Flying, first strike,
/// lifelink, protection from Demons and from Dragons". Each quality is its own ability (CR 702.16g), in printed order:
/// a color, a card type, a subtype, snow, a mana value, multicolored or monocolored. The family keeps the name it had
/// when it read colors alone, so the lines it read then are cited as before.
/// <para>Left unread: "from each color" and "from everything" (CR 702.16h–j), a quality the engine does not read, "from
/// colorless" (no game plays it), a list with any other keyword, a leveler's line, and a chosen quality.</para>
/// <para>Parameters: the items joined by ';' in printed order, a keyword in lower case and a quality as printed:
/// <c>flying;black;red</c>.</para>
/// </summary>
public sealed class IntrinsicColorProtectionFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "intrinsic-color-protection";
    private const string Protection = "protection from ";
    private const string From = "from ";
    private const string AndFrom = "and from ";

    public IntrinsicColorProtectionFamily() : base(FamilyName, "CR 207.2", "CR 702.9b", "CR 702.7b", "CR 702.16a", "CR 702.16b–g") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349227960",
            Form = ProofForm.Scenarios,
        };

    // Every line of this family holds these words; asked before a string is built.
    protected override IReadOnlyList<string> RequiredWords { get; } = ["rotection from "];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        // A leveler's or a class's line applies only in its section (CR 711.2, 716.2).
        if (printed.Section.Kind != SectionKind.None || printed.Face is not null || !LineText.HasOneFace(card)
            || card.Faces.Count != 0 || !LineText.IsA(card, "Creature")) return null;

        var bare = LineText.Bare(text);
        List<string> chunks = [];
        foreach (var part in bare.Split(", "))
        {
            // "from blue, from black, and from red" is one phrase of the list.
            if (chunks.Count > 0 && (part.StartsWith(From, StringComparison.Ordinal) || part.StartsWith(AndFrom, StringComparison.Ordinal)))
                chunks[^1] += ", " + part;
            else chunks.Add(part);
        }
        List<string> items = [];
        for (var i = 0; i < chunks.Count; i++)
        {
            if (CombatKeywordFamily.Keywords.FirstOrDefault(k => chunks[i] == (i == 0 ? Capitalised(k) : k)) is { } keyword)
                items.Add(keyword);
            else if (chunks[i].StartsWith(i == 0 ? Capitalised(Protection) : Protection, StringComparison.Ordinal))
                items.AddRange(ProtectionQuality.Tokens(chunks[i]));
            else return null;
        }
        var reading = new LineReading(Name, string.Join(';', items));
        return PrintLine(reading) == bare ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (Items(reading) is not { } items) return null;
        List<string> chunks = [];
        for (var i = 0; i < items.Count;)
        {
            if (items[i].Quality is null)
            {
                chunks.Add(items[i++].Text);
                continue;
            }
            // Qualities next to each other are printed as one phrase.
            List<string> run = [];
            while (i < items.Count && items[i].Quality is not null) run.Add(items[i++].Text);
            chunks.Add(Protection + (run.Count <= 2 ? string.Join(" " + AndFrom, run)
                : $"{string.Join(", " + From, run[..^1])}, {AndFrom}{run[^1]}"));
        }
        return Capitalised(string.Join(", ", chunks));
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family != Name || Items(reading) is not { } items ? null : new Seq<AbilityDef>(items.Select(item => item.Quality switch
        {
            null => new AbilityDef.Keyword(Capitalised(item.Text)),
            ProtectionQuality.OfColor(var color) => new ColorProtectionDef(color),
            _ => (AbilityDef)new ProtectionDef(item.Text),
        }));

    // The keywords and qualities of a reading, each once and with at least one quality; a color has its lower-case word.
    private static List<(string Text, ProtectionQuality? Quality)>? Items(LineReading reading)
    {
        if (reading.Self is not null || reading.Rest is not null) return null;
        List<(string, ProtectionQuality?)> items = [];
        HashSet<ProtectionQuality> qualities = [];
        HashSet<string> keywords = [];
        foreach (var word in reading.Parameters.Split(';'))
        {
            if (CombatKeywordFamily.Keywords.Contains(word))
            {
                if (!keywords.Add(word)) return null;
                items.Add((word, null));
                continue;
            }
            if (ProtectionGrantDef.Read(word) is not { Quality: var quality } || !qualities.Add(quality)
                || quality is ProtectionQuality.Colorless or ProtectionQuality.AnyColor
                || quality is ProtectionQuality.OfColor(var color) && word != color.ToString().ToLowerInvariant()) return null;
            items.Add((word, quality));
        }
        return qualities.Count == 0 ? null : items;
    }

    private static string Capitalised(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) => ability switch
    {
        ColorProtectionDef { Color: var color } =>
            AbilitySourceCall.Needing($"WithAbility(new ColorProtectionDef(ManaColor.{color}))", "Majik.Core.ValueObjects"),
        ProtectionDef { Text: var text } =>
            new AbilitySourceCall($"WithAbility(new ProtectionDef({DefinitionLiterals.Literal(text)}))"),
        _ => null,
    };
}
