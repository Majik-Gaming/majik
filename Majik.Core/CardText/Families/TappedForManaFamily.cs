using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever you tap a [permanent] for mana, add ...": the triggered mana abilities of a permanent being tapped
/// (CR 605.1b, 605.4a, 106.12a), in their three wordings ("you tap", "a player taps ... that player adds", "is tapped
/// for mana, its controller adds"). The added mana is the printed symbols or one mana of any type the permanent
/// produced; "for {C}" asks for colorless mana. The permanent's noun is from a closed table of card types, subtypes,
/// supertypes and tokens; a condition, a second sentence, a counted amount, a limit on spending or any other noun leaves
/// the line unread. Also read: "enchanted land" and "enchanted Forest" (printed mana, one mana of the chosen color, two
/// mana in any combination), damage to the player who tapped as part of the same ability, and "a land's ability causes
/// you to add mana of the chosen color".</summary>
public sealed partial class TappedForManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "tapped-for-mana";

    private sealed record Noun(string Key, string Subject, string Produced, ObjectFilter What);

    private static ObjectFilter Is(CardType type) => ObjectFilter.Is(type);

    private static readonly Noun[] Nouns =
    [
        new("permanent", "a permanent", "permanent", ObjectFilter.Any),
        new("nonland-permanent", "a nonland permanent", "permanent", !Is(CardType.Land)),
        new("land", "a land", "land", Is(CardType.Land)),
        new("basic-land", "a basic land", "land", ObjectFilter.Is(CardSupertype.Basic) & Is(CardType.Land)),
        new("creature", "a creature", "creature", Is(CardType.Creature)),
        new("land-creature", "a land creature", "land", Is(CardType.Land) & Is(CardType.Creature)),
        new("artifact-token", "an artifact token", "artifact token", Is(CardType.Artifact) & ObjectFilter.Token),
        new("swamp", "a Swamp", "land", ObjectFilter.Is(CardSubtype.Swamp)),
        new("forest", "a Forest", "land", ObjectFilter.Is(CardSubtype.Forest)),
        new("mountain", "a Mountain", "land", ObjectFilter.Is(CardSubtype.Mountain)),
        new("mountain-forest-plains", "a Mountain, Forest, or Plains", "land",
            ObjectFilter.Is(CardSubtype.Mountain) | ObjectFilter.Is(CardSubtype.Forest) | ObjectFilter.Is(CardSubtype.Plains)),
    ];

    /// <summary>The added mana that reads "one mana of any type that ... produced".</summary>
    private const string Produced = "produced";

    private const char Separator = ';';

    [GeneratedRegex(@"^(?:an additional )?(?<symbols>(?:\{[WUBRGC]\})+)$")]
    private static partial Regex Symbols();

    public TappedForManaFamily()
        : base(FamilyName, "CR 106.12", "CR 106.12a", "CR 109.5", "CR 605.1b", "CR 605.4a", "CR 607.2d", "CR 303.4") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352986107" };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["Whenever ", " add"];

    private const string ManaAddedLine =
        "Whenever a land's ability causes you to add one or more mana of the chosen color, add an additional one mana of that color.";
    private const string ManaAdded = "mana-added;chosen";
    private const string AttachedHead = "Whenever enchanted ";
    private const string AttachedTail = " is tapped for mana, its controller adds ";
    private const string Attached = "attached";
    private const string Chosen = "chosen";
    private const string Two = "two";
    private const string ChosenWords = "an additional one mana of the chosen color";
    private const string TwoWords = "an additional two mana in any combination of colors";
    private const string DamageHead = ", and this enchantment deals ";
    private const string DamageTail = " damage to the player";

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            return null;
        var line = LineText.Bare(text);
        if (line == ManaAddedLine)
            return AsEntersChoiceFamily.ChoosesOnce(card, AsEntersChoiceFamily.ColorWords) ? new LineReading(Name, ManaAdded) : null;
        if (line.StartsWith(AttachedHead, StringComparison.Ordinal)) return ReadAttached(line, card);
        if (!line.Contains(" for ", StringComparison.Ordinal)) return null;
        if (line.EndsWith(DamageTail + ".", StringComparison.Ordinal)) return ReadWithDamage(line, card);
        foreach (var wording in Enum.GetValues<TapWording>())
            foreach (var noun in Nouns)
                foreach (var colorless in new[] { false, true })
                {
                    var head = Head(wording, noun, colorless);
                    if (!line.StartsWith(head, StringComparison.Ordinal) || !line.EndsWith('.')) continue;
                    var added = line[head.Length..^1];
                    var reading = Encode(wording, noun, colorless, added);
                    // The reading prints back as this line, so no word of it is dropped or widened.
                    if (reading is not null && PrintLine(reading) == line) return reading;
                }
        return null;
    }

    // CR 303.4: "enchanted land" asks only of the permanent the Aura is on.
    private LineReading? ReadAttached(string line, CardEntity card)
    {
        var at = line.IndexOf(AttachedTail, StringComparison.Ordinal);
        if (at < 0 || !line.EndsWith('.') || !card.TypeLine.Contains("Aura", StringComparison.Ordinal)) return null;
        var noun = line[AttachedHead.Length..at];
        var added = line[(at + AttachedTail.Length)..^1];
        var adds = added == ChosenWords ? Chosen : added == TwoWords ? Two
            : added.StartsWith("an additional ", StringComparison.Ordinal) ? added["an additional ".Length..] : null;
        if (adds is null || adds == Chosen && !AsEntersChoiceFamily.ChoosesOnce(card, AsEntersChoiceFamily.ColorWords)) return null;
        var reading = new LineReading(Name, string.Join(Separator, Attached, noun, adds));
        return PrintLine(reading) == line ? reading : null;
    }

    // The damage is the second instruction of the same mana ability: only with "a player taps a land".
    private LineReading? ReadWithDamage(string line, CardEntity card)
    {
        var at = line.IndexOf(DamageHead, StringComparison.Ordinal);
        if (at < 0 || !card.TypeLine.Contains("Enchantment", StringComparison.Ordinal)) return null;
        var amount = line[(at + DamageHead.Length)..^(DamageTail.Length + 1)];
        var land = Nouns.Single(n => n.Key == "land");
        if (line[..at] != Head(TapWording.APlayerTaps, land, colorless: false) + $"one mana of any type that {land.Produced} produced")
            return null;
        var reading = new LineReading(Name, string.Join(Separator, TapWording.APlayerTaps, land.Key, "mana", Produced, "plain", amount));
        return PrintLine(reading) == line ? reading : null;
    }

    private static TappedForManaDef? AttachedDef(string parameters)
    {
        if (parameters.Split(Separator) is not [Attached, var noun, var adds]
            || noun is not ("land" or "Forest" or "Plains" or "Island" or "Swamp" or "Mountain")) return null;
        var what = noun == "land" ? Is(CardType.Land) : ObjectFilter.Is(Enum.Parse<CardSubtype>(noun));
        var mana = adds == Chosen ? TappedMana.ChosenColor : adds == Two ? TappedMana.TwoInAnyCombination : TappedMana.Printed;
        if (mana == TappedMana.Printed && !Symbols().IsMatch(adds)) return null;
        return new(TapWording.IsTapped, what, ForColorless: false, mana == TappedMana.Printed ? adds : null,
            Additional: true, Attached: true, Mana: mana);
    }

    private static int? DamageOf(string parameters) =>
        parameters.Split(Separator) is [var word, "land", "mana", Produced, "plain", var amount]
        && word == TapWording.APlayerTaps.ToString()
        && int.TryParse(amount, out var damage) && damage > 0 && damage.ToString() == amount ? damage : null;

    private static string Head(TapWording wording, Noun noun, bool colorless)
    {
        var made = colorless ? "{C}" : "mana";
        return wording switch
        {
            TapWording.YouTap => $"Whenever you tap {noun.Subject} for {made}, add ",
            TapWording.APlayerTaps => $"Whenever a player taps {noun.Subject} for {made}, that player adds ",
            _ => $"Whenever {noun.Subject} is tapped for {made}, its controller adds ",
        };
    }

    private LineReading? Encode(TapWording wording, Noun noun, bool colorless, string added)
    {
        var additional = added.StartsWith("an additional ", StringComparison.Ordinal);
        string adds;
        if (added == $"one mana of any type that {noun.Produced} produced") adds = Produced;
        else if (Symbols().Match(added) is { Success: true } symbols) adds = symbols.Groups["symbols"].Value;
        else return null;
        return new LineReading(Name, string.Join(Separator, wording, noun.Key, colorless ? "C" : "mana", adds,
            additional ? "additional" : "plain"));
    }

    private sealed record Parsed(TapWording Wording, Noun Noun, bool Colorless, string? Adds, bool Additional);

    // Only the combinations the pool prints and the family's games play: "for {C}" only with "you tap" and fixed mana,
    // "that player adds" only the produced type, "its controller adds" only fixed additional mana.
    private static Parsed? Parse(string parameters)
    {
        if (parameters.Split(Separator) is not [var word, var key, var made, var adds, var more]
            || !Enum.TryParse<TapWording>(word, out var wording) || wording.ToString() != word
            || Nouns.FirstOrDefault(n => n.Key == key) is not { } noun
            || made is not ("C" or "mana") || more is not ("additional" or "plain")
            || adds != Produced && !Symbols().IsMatch(adds))
            return null;
        var colorless = made == "C";
        var fixedMana = adds != Produced;
        var additional = more == "additional";
        if (!fixedMana && (additional || colorless || wording == TapWording.IsTapped)
            || colorless && wording != TapWording.YouTap
            || fixedMana && wording == TapWording.APlayerTaps
            || !additional && fixedMana && wording != TapWording.YouTap) return null;
        return new(wording, noun, colorless, fixedMana ? adds : null, additional);
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }) return null;
        if (reading.Parameters == ManaAdded) return ManaAddedLine;
        if (AttachedDef(reading.Parameters) is { } attached)
        {
            var words = attached.Mana switch
            {
                TappedMana.ChosenColor => ChosenWords,
                TappedMana.TwoInAnyCombination => TwoWords,
                _ => "an additional " + attached.Adds,
            };
            return AttachedHead + reading.Parameters.Split(Separator)[1] + AttachedTail + words + ".";
        }

        if (DamageOf(reading.Parameters) is { } damage)
            return Head(TapWording.APlayerTaps, Nouns.Single(n => n.Key == "land"), colorless: false)
                + "one mana of any type that land produced" + DamageHead + damage + DamageTail + ".";
        if (Parse(reading.Parameters) is not { } read) return null;
        var adds = read.Adds is null ? $"one mana of any type that {read.Noun.Produced} produced"
            : (read.Additional ? "an additional " : "") + read.Adds;
        return Head(read.Wording, read.Noun, read.Colorless) + adds + ".";
    }

    private static TappedForManaDef Def(Parsed read) =>
        new(read.Wording, read.Noun.What, read.Colorless, read.Adds, read.Additional);

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (PrintLine(reading) is null) return null;
        if (reading.Parameters == ManaAdded) return Seq.Of<AbilityDef>(new ManaAddedDef());
        if (AttachedDef(reading.Parameters) is { } attached) return Seq.Of<AbilityDef>(attached);
        if (DamageOf(reading.Parameters) is { } damage)
            return Seq.Of<AbilityDef>(new TappedForManaDef(TapWording.APlayerTaps, Is(CardType.Land), ForColorless: false, Adds: null,
                Additional: false, Damage: damage));
        return Parse(reading.Parameters) is { } read ? Seq.Of<AbilityDef>(Def(read)) : null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is ManaAddedDef)
            return AbilitySourceCall.Needing("WithAbility(new ManaAddedDef())", ["Majik.Core.Definitions"]);
        if (ability is not TappedForManaDef tapped) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (writer.Filter(tapped.What) is not { } what) return null;
        var adds = tapped.Adds is { } printed ? DefinitionLiterals.Literal(printed) : "null";
        var more = (tapped.Attached ? ", Attached: true" : "")
            + (tapped.Mana != TappedMana.Printed ? $", Mana: TappedMana.{tapped.Mana}" : "")
            + (tapped.Damage != 0 ? $", Damage: {DefinitionLiterals.Number(tapped.Damage)}" : "");
        return AbilitySourceCall.Needing(
            $"WithAbility(new TappedForManaDef(TapWording.{tapped.Wording}, {what}, {Lower(tapped.ForColorless)}, {adds}, {Lower(tapped.Additional)}{more}))",
            ["Majik.Core.Definitions", .. writer.Namespaces]);
    }

    private static string Lower(bool value) => value ? "true" : "false";
}
