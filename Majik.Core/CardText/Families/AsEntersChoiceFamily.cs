using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"As this [permanent] enters, choose [a color / a creature type / another creature you control / a list of card
/// types]." The choice line alone, apart from the lines that use it (CR 614.1c, 614.12, 607.2d): a line that reads the
/// choice asks for exactly one line of this kind on its card. The pairs another family reads whole (a creature type that a
/// copied spell or a look at the top card reads) stay that family's.</summary>
public sealed partial class AsEntersChoiceFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "as-enters-choice";

    internal const string CardNameWords = "a card name";
    internal const string ColorWords = "a color";
    internal const string CreatureTypeWords = "a creature type";
    internal const string CreatureWords = "another creature you control";
    internal const string CardTypeWords = "artifact, creature, enchantment, instant, or sorcery";

    // A citation's parameters hold no comma, so the printed list of types is named.
    private const string CardTypeParameter = "a card type";

    // "Creatures of the chosen type your opponents control get -1/-1.": the chosen type is one to hurt.
    private const string HurtsTheChosenType = "of the chosen type your opponents control get -";

    private static readonly AsEntersChoiceDef CardName = AsEntersChoiceDef.OfCardName();
    private static readonly AsEntersChoiceDef Color = AsEntersChoiceDef.OfColor();
    private static readonly AsEntersChoiceDef Type = new();
    private static readonly AsEntersChoiceDef HurtType = new() { AgainstOpponents = true };
    private static readonly AsEntersChoiceDef HurtEverywhere = new() { AgainstOpponents = true, HurtsOwnCreatures = true };

    public AsEntersChoiceFamily() : base(FamilyName, "CR 105.4", "CR 205.2a", "CR 205.3m", "CR 607.2d", "CR 614.1c", "CR 614.12") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=353010826" };

    [GeneratedRegex(@"\AAs (?<self>this (?:artifact|creature|land|enchantment|Aura)|~) enters, choose (?<what>a card name|a color|a creature type|another creature you control|artifact, creature, enchantment, instant, or sorcery)\.\z")]
    private static partial Regex Shape();

    protected override IReadOnlyList<string> RequiredWords { get; } = [" enters, choose "];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            return null;
        var line = LineText.Bare(text);
        // A card names itself where an older printing did not say "this ...".
        if (card.Name.Length > 0) line = line.Replace("As " + card.Name + " enters,", "As ~ enters,", StringComparison.Ordinal);
        if (Shape().Match(line) is not { Success: true } match) return null;
        var what = match.Groups["what"].Value;
        var self = match.Groups["self"].Value;
        // Only the artifact wording of the list of types is printed, and only it is played.
        if (what == CardTypeWords && self != "this artifact") return null;
        // These two read their choice line together with the line that uses it.
        if (what == CreatureTypeWords && ReadWithItsUse(card, text)) return null;
        return new LineReading(Name, $"{(what == CardTypeWords ? CardTypeParameter : what)};{self}");
    }

    /// <summary>CR 607.2d: a line that reads "the chosen ..." is read only where exactly one line of its card chooses it.</summary>
    internal static bool ChoosesOnce(CardEntity card, string what)
    {
        var chooses = 0;
        foreach (var line in PrintedLines.Of(card))
            if (line.Text.EndsWith($" enters, choose {what}.", StringComparison.Ordinal)) chooses++;
        return chooses == 1;
    }

    private static bool ReadWithItsUse(CardEntity card, string text) =>
        text == LinkedCreatureTypeCopyFamily.ChooseType
            && PrintedLines.Of(card).Any(line => line.Text == LinkedCreatureTypeCopyFamily.CopySpell)
        || text == LinkedCreatureTypeLibraryFamily.ChooseType
            && PrintedLines.Of(card).Any(line => line.Text == LinkedCreatureTypeLibraryFamily.ReduceCost);

    private static (string What, string Self)? Parse(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } && reading.Parameters.Split(';') is [var token, var self]
        && (token == CardTypeParameter ? CardTypeWords : token) is var what
        && Shape().IsMatch($"As {self} enters, choose {what}.") && (what != CardTypeWords || self == "this artifact")
            ? (what, self) : null;

    protected override string? PrintLine(LineReading reading) => Parse(reading) is var (what, self)
        ? $"As {self} enters, choose {what}." : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => Parse(reading)?.What switch
    {
        CardNameWords => Seq.Of<AbilityDef>(CardName),
        ColorWords => Seq.Of<AbilityDef>(Color),
        CreatureTypeWords => Seq.Of<AbilityDef>(Type),
        CreatureWords => Seq.Of<AbilityDef>(AffectedLinkedFamily.Setter),
        CardTypeWords => Seq.Of<AbilityDef>(CostModifierFamily.ReadCardTypeChoice($"As this artifact enters, choose {CardTypeWords}.")!),
        _ => null,
    };

    // The bots rank the opponents' types first where the chosen type is hurt (Rule 607.2d: the card's other line says so).
    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading)
    {
        if (Parse(reading)?.What != CreatureTypeWords) return Define(reading);
        foreach (var line in PrintedLines.Of(card))
        {
            if (line.Text.Contains(HurtsTheChosenType, StringComparison.Ordinal)) return Seq.Of<AbilityDef>(HurtType);
            if (line.Text.StartsWith("All creatures of the chosen type get -", StringComparison.Ordinal)
                && StaticClause.ReadGroupBonus(line.Text) is { Size.Values.Toughness: < 0 })
                return Seq.Of<AbilityDef>(HurtEverywhere);
        }
        return Seq.Of<AbilityDef>(Type);
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not AsEntersChoiceDef choice) return null;
        if (choice == CardName) return new("WithAbility(AsEntersChoiceDef.OfCardName())");
        if (choice == Color) return new("WithAbility(AsEntersChoiceDef.OfColor())");
        if (choice == HurtType) return new("WithAbility(new AsEntersChoiceDef() { AgainstOpponents = true })");
        if (choice == HurtEverywhere)
            return new("WithAbility(new AsEntersChoiceDef() { AgainstOpponents = true, HurtsOwnCreatures = true })");
        if (choice == AffectedLinkedFamily.Setter)
            return AbilitySourceCall.Needing(
                "WithAbility(new AsEntersChoiceDef(ChoiceSlot.Creature, ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl "
                + $"& ObjectFilter.Other, {DefinitionLiterals.Literal(choice.Prompt)}))",
                "Majik.Core.Cards.Types", "Majik.Core.Definitions", "Majik.Core.Targeting");
        if (choice.Slot != ChoiceSlot.CardType) return null;
        return AbilitySourceCall.Needing(
            $"WithAbility(new AsEntersChoiceDef(Seq.Of({string.Join(", ", choice.CardTypes.Select(type => $"CardType.{type}"))}), "
            + $"{DefinitionLiterals.Literal(choice.Prompt)}))",
            "Majik.Core.Cards.Types", "Majik.Core.Definitions");
    }
}
