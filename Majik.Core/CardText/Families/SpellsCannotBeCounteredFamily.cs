using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The complete line "[Kind] spells [you control] can't be countered." of a permanent of one face (CR 101.2, 604.1,
/// 611.3a): every spell of the kind, the controller's alone with "you control" (CR 109.5). The kind is read with the words
/// of the cost reductions (<see cref="CostModifierFamily.ReadFilterWords"/>): card types, subtypes, colours, "non",
/// "and", and a list; a kind with a word it has none for is not read, nor are "by [kind] spells", "this turn", a
/// condition, or "spells and abilities".
/// </summary>
public sealed partial class SpellsCannotBeCounteredFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "spells-cant-be-countered";
    private const string Suffix = " can't be countered.";
    private const string Controlled = " you control";
    private static readonly string[] PermanentTypes = ["Artifact", "Creature", "Enchantment", "Land", "Planeswalker", "Battle"];

    [GeneratedRegex(@"\A(?:(?<kind>.+) spells|Spells)(?: you control)?\z")]
    private static partial Regex Subject();

    public SpellsCannotBeCounteredFamily() : base(FamilyName, "CR 101.2", "CR 109.5", "CR 604.1", "CR 611.3a", "CR 613.1f") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985395",
            Form = ProofForm.Scenarios,
            Exclusions =
            [
                new(Scenario.Replacement, "CR 101.2, 614.1: that a spell can't be countered is not an event a replacement changes"),
            ],
        };

    // A citation holds no comma, so a list's commas are written "+".
    public override string Cite(LineReading reading) => base.Cite(reading).Replace(',', '+');

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) => base.UnciteCore(citation.Replace('+', ','), card);

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text) =>
        text.EndsWith(Suffix, StringComparison.Ordinal) && line.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card)
        && PermanentTypes.Any(type => LineText.IsA(card, type))
        && Read(text[..^Suffix.Length]) is not null
            ? new LineReading(FamilyName, text[..^Suffix.Length]) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading.Family == FamilyName && reading is { Self: null, Rest: null } && Read(reading.Parameters) is not null
            ? reading.Parameters + Suffix : null;

    // The definition a subject such as "Creature spells you control" stands for, only when it prints back as every word.
    private static SpellsCannotBeCounteredDef? Read(string subject)
    {
        var match = Subject().Match(subject);
        if (!match.Success) return null;
        CostSpellFilter? filter = new CostSpellFilter.Any();
        if (match.Groups["kind"].Success)
        {
            var words = match.Groups["kind"].Value.Replace(", and ", ", ", StringComparison.Ordinal).Split(", ");
            filter = null;
            foreach (var word in words)
            {
                if (CostModifierFamily.ReadFilterWords(word, eachSpell: false) is not { } one) return null;
                filter = filter is null ? one : new CostSpellFilter.Either(filter, one, UsesAnd: true);
            }
        }

        var def = new SpellsCannotBeCounteredDef(filter!, subject.EndsWith(Controlled, StringComparison.Ordinal));
        return Print(def) == subject ? def : null;
    }

    private static string Print(SpellsCannotBeCounteredDef def)
    {
        var whose = def.YoursOnly ? Controlled : "";
        if (def.Filter is CostSpellFilter.Any) return "Spells" + whose;
        var words = Words(def.Filter);
        var kind = words.Count < 3 ? string.Join(" and ", words) : $"{string.Join(", ", words.SkipLast(1))}, and {words[^1]}";
        return $"{char.ToUpperInvariant(kind[0])}{kind[1..]} spells{whose}";

        // "Instant, sorcery, and Dragon": a chain of "and" is one list.
        static List<string> Words(CostSpellFilter filter) => filter is CostSpellFilter.Either { UsesAnd: true } either
            ? [.. Words(either.Left), .. Words(either.Right)]
            : [CostModifierFamily.Print(filter)];
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is null ? null : Seq.Of<AbilityDef>(Read(reading.Parameters)!);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not SpellsCannotBeCounteredDef def || Read(Print(def)) != def) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var filter = def.Filter is CostSpellFilter.Any ? "new CostSpellFilter.Any()" : SpellCostReductionFamily.SourceOf(def.Filter, namespaces);
        return filter is null ? null : AbilitySourceCall.Needing(
            $"WithAbility(new SpellsCannotBeCounteredDef({filter}, {(def.YoursOnly ? "true" : "false")}))", [.. namespaces]);
    }
}
