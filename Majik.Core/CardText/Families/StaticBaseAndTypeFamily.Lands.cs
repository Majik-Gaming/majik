using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBaseAndTypeFamily
{
    private const string LandCitation = "land ";
    private const string EveryBasic = "every basic land type";
    private const string EnchantedLand = "Enchanted land is ";
    private const string EachLand = "Each land is ";
    private const string AllLands = "All lands are ";
    private const string NonbasicLands = "Nonbasic lands are ";
    private const string ControlledLands = "Lands you control are ";

    private static readonly ObjectFilter Lands = ObjectFilter.Is(CardType.Land);
    private static readonly Selector AllLand = Selector.Permanents(Lands);
    private static readonly Selector NonbasicLand = Selector.Permanents(Lands & !ObjectFilter.Is(CardSupertype.Basic));
    private static readonly Selector YourLand = Selector.Permanents(Lands & ObjectFilter.YouControl);
    private static readonly Selector Enchanted = Selector.AttachedToMatching(Lands);

    private static readonly Regex LandSpelling = new(
        $@"\A(?<subject>{EnchantedLand}|{EachLand}|{AllLands}|{NonbasicLands}|{ControlledLands})"
        + @"(?<types>[^.]+?)(?<add> in addition to (?:its|their) other (?<land>land )?types)?\.\z",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);

    private static bool StartsLandClause(string text) =>
        text.StartsWith(EnchantedLand, StringComparison.Ordinal) || text.StartsWith(EachLand, StringComparison.Ordinal)
        || text.StartsWith(AllLands, StringComparison.Ordinal) || text.StartsWith(NonbasicLands, StringComparison.Ordinal)
        || text.StartsWith(ControlledLands, StringComparison.Ordinal);

    // CR 305.6–7, 613.1d. Use the layer engine's land-type replacement or addition;
    // each basic subtype supplies its own intrinsic mana ability through the current characteristics.
    private sealed record LandClause(string Subject, CardSubtype[] Types, bool Add, bool LandTypes, bool AllBasics)
    {
        private bool Singular => Subject is EachLand or EnchantedLand;

        public string Text()
        {
            string names;
            if (AllBasics)
                names = EveryBasic;
            else if (Singular)
            {
                var first = Types[0].ToString();
                names = $"{LineText.Article(first)} {first}{Join(Types.Skip(1).Select(type => type.ToString()), Types.Length)}";
            }
            else
                names = Plural(Types[0]) + Join(Types.Skip(1).Select(Plural), Types.Length);
            var suffix = Add ? $" in addition to {(Singular ? "its" : "their")} other {(LandTypes ? "land " : "")}types" : "";
            return $"{Subject}{names}{suffix}.";

            static string Plural(CardSubtype type) => type == CardSubtype.Plains ? "Plains" : type + "s";
            static string Join(IEnumerable<string> rest, int count) => count switch
            {
                1 => "",
                2 => " and " + rest.Single(),
                _ => ", " + string.Join(", ", rest.Take(count - 2)) + ", and " + rest.Last(),
            };
        }

        public AbilityDef.Static Define()
        {
            var affected = Subject switch
            {
                EnchantedLand => Enchanted,
                NonbasicLands => NonbasicLand,
                ControlledLands => YourLand,
                _ => AllLand,
            };
            var change = Add ? TypeChange.Add(subtypes: Types) : TypeChange.SetLandTypes(Types);
            return new(ContinuousEffectDef.Of(affected, new LayerPart.Type(change)));
        }
    }

    private LineReading? ReadLand(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card.Faces.Count != 0 || card.Layout is not ("normal" or null)
            || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var bare = LineText.Bare(text);
        if (LandSpelling.Match(bare) is not { Success: true } match) return null;
        var names = match.Groups["types"].Value;
        var subject = match.Groups["subject"].Value;
        var singular = subject is EachLand or EnchantedLand;
        var all = names == EveryBasic;
        var add = match.Groups["add"].Success;
        if (all && !add) return null;
        if (singular && names.StartsWith("a ", StringComparison.Ordinal)) names = names[2..];
        else if (singular && names.StartsWith("an ", StringComparison.Ordinal)) names = names[3..];
        CardSubtype[]? types = all ? [.. BasicLandManaColors.Types] : ReadTypes(names.Replace(", and ", "/", StringComparison.Ordinal)
            .Replace(" and ", "/", StringComparison.Ordinal).Replace(", ", "/", StringComparison.Ordinal), singular);
        if (types is null) return null;
        var clause = new LandClause(subject, types, add, match.Groups["land"].Success, all);
        if (clause.Text() != bare) return null;
        if (subject == EnchantedLand)
        {
            var printedTypes = TypeLineParser.Parse(card.TypeLine);
            if (!printedTypes.Types.Contains(CardType.Enchantment) || !printedTypes.Subtypes.Contains(CardSubtype.Aura)
                || !PrintedLines.Of(card).Any(line => line.Text == "Enchant land" && LineText.IsUnconditional(line))) return null;
        }

        var group = subject switch
        {
            EnchantedLand => "attached",
            EachLand => "each",
            AllLands => "all",
            NonbasicLands => "nonbasic",
            _ => "controlled",
        };
        var operation = !add ? "set" : clause.LandTypes ? "add-land" : "add";
        return new(Name, $"{LandCitation}{group} {operation} {(all ? "every" : string.Join("/", types))}");
    }

    private static LandClause? ParseLand(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }
            || !reading.Parameters.StartsWith(LandCitation, StringComparison.Ordinal)
            || reading.Parameters[LandCitation.Length..].Split(' ') is not [var group, var operation, var names]) return null;
        var subject = group switch
        {
            "attached" => EnchantedLand,
            "each" => EachLand,
            "all" => AllLands,
            "nonbasic" => NonbasicLands,
            "controlled" => ControlledLands,
            _ => null,
        };
        if (subject is null || operation is not ("set" or "add" or "add-land")) return null;
        var all = names == "every";
        var add = operation != "set";
        if (all && !add) return null;
        CardSubtype[]? types = all ? [.. BasicLandManaColors.Types] : ReadTypes(names, singular: true);
        return types is null || !all && string.Join("/", types) != names
            ? null : new LandClause(subject, types, add, operation == "add-land", all);
    }

    private static CardSubtype[]? ReadTypes(string names, bool singular)
    {
        var words = names.Split('/');
        var vocabulary = singular ? BasicLandWords.Singular : BasicLandWords.Plural;
        var types = new CardSubtype[words.Length];
        for (var i = 0; i < words.Length; i++)
            if (!vocabulary.TryGetValue(words[i], out types[i])) return null;
        return types.Distinct().Count() == types.Length ? types : null;
    }

    private static AbilitySourceCall? WriteLand(AbilityDef.Static frame, string cardName)
    {
        if (frame.Effect.Parts is not [LayerPart.Type { Change: var change }]) return null;
        var (method, types) = change switch
        {
            TypeChange.SetLandSubtypes set => ("SetLandTypes", set.LandTypes),
            TypeChange.AddTypes([], var subtypes, []) => ("Add", subtypes),
            _ => default,
        };
        if (method is null || types.IsDefaultOrEmpty || !types.All(BasicLandManaColors.IsBasicLandSubtype)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var selector = frame.Effect.Affects switch
        {
            AttachedToSelector attached when frame.Effect.Affects == Enchanted && writer.Filter(attached.Filter) is { } filter =>
                $"Selector.AttachedToMatching({filter})",
            ZoneSelector group when (group == AllLand || group == NonbasicLand || group == YourLand)
                && writer.Filter(group.Filter) is { } filter => $"Selector.Permanents({filter})",
            _ => null,
        };
        if (selector is null) return null;
        var subtypesText = string.Join(", ", types.Select(type => $"CardSubtype.{type}"));
        var arguments = method == "Add" ? $"subtypes: [{subtypesText}]" : subtypesText;
        return AbilitySourceCall.Needing($"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of({selector},\n"
            + $"            new LayerPart.Type(TypeChange.{method}({arguments})))))", ["Majik.Core.Layers", .. writer.Namespaces]);
    }
}
