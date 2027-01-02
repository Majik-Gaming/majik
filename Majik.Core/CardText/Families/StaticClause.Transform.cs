using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    private const string BaseSize = "base power and toughness ";
    private const string CreatureBearer = "As long as enchanted permanent is a creature, it ";
    private const string AddsColorsAndTypes = " in addition to its other colors and types";
    private const string AddsTypes = " in addition to its other types";
    private const string AddsCreatureTypes = " in addition to its other creature types";
    private const string LosesOtherTypes = ", and it loses all other abilities, card types, and creature types";

    [GeneratedRegex(@"(?:, and |, | and |\. It )(?=(?:gets|has|is|loses|get|have|are|lose|can't) )", RegexOptions.CultureInvariant)]
    private static partial Regex TransformJoin();

    internal static bool StartsAttachedTransform(string line) =>
        line.StartsWith("Enchanted creature ", StringComparison.Ordinal)
        || line.StartsWith("Equipped creature ", StringComparison.Ordinal)
        || line.StartsWith("Enchanted permanent ", StringComparison.Ordinal)
        || line.StartsWith(CreatureBearer, StringComparison.Ordinal);

    // A transformation extends the ordinary attached bonus. Require at least one
    // characteristic the bonus family does not read, and carry every clause or none.
    internal static LayerPart[]? ReadTransformParts(string body, bool plural = false)
    {
        if (!body.EndsWith('.')) return null;
        var losesOtherTypes = !plural && body.AsSpan(0, body.Length - 1).EndsWith(LosesOtherTypes, StringComparison.Ordinal);
        if (losesOtherTypes) body = body[..^(LosesOtherTypes.Length + 1)] + ", and loses all other abilities.";
        var get = plural ? "get " : "gets ";
        var have = plural ? "have " : "has ";
        var lose = plural ? "lose " : "loses ";
        var be = plural ? "are " : "is ";
        List<LayerPart> parts = [];
        var removesOtherAbilities = false;
        var hasTransform = false;
        foreach (var clause in TransformJoin().Split(body[..^1]))
        {
            if (clause.StartsWith(get, StringComparison.Ordinal))
            {
                var amounts = clause[get.Length..].Split('/');
                if (amounts is not [var power, var toughness] || Change.Read(power, toughness) is not { } bonus) return null;
                parts.Add(bonus.LayerPart());
            }
            else if (clause.StartsWith(have + BaseSize, StringComparison.Ordinal))
            {
                if (ReadBaseSize(clause[(have.Length + BaseSize.Length)..]) is not { } size) return null;
                parts.Add(size);
                hasTransform = true;
            }
            else if (clause.StartsWith(have, StringComparison.Ordinal))
            {
                if (StaticBonusFamily.KeywordsOf(clause[have.Length..]) is not { } keywords) return null;
                parts.Add(new LayerPart.Abilities(AbilityChange.AddKeywords([.. keywords.Select(SliceInfo.Sentence)])));
            }
            else if (clause.StartsWith(lose, StringComparison.Ordinal))
            {
                var lost = clause[lose.Length..];
                if (lost is "all abilities" or "all other abilities")
                {
                    removesOtherAbilities = lost == "all other abilities";
                    parts.Add(new LayerPart.Abilities(AbilityChange.RemoveAll));
                }
                else if (StaticBonusFamily.IsReadKeyword(lost))
                    parts.Add(new LayerPart.Abilities(AbilityChange.RemoveKeyword(SliceInfo.Sentence(lost))));
                else return null;
                hasTransform = true;
            }
            else if (!plural && clause == "is goaded")
                parts.Add(new LayerPart.Rule(new RuleChange.Goad()));
            else if (clause.StartsWith(be, StringComparison.Ordinal))
            {
                if (!(plural ? ReadAddedGroupType(clause[be.Length..], parts) : ReadForm(clause[be.Length..], parts)))
                    return null;
                hasTransform = true;
            }
            else if (clause is "can't attack" or "can't attack or block")
            {
                parts.Add(new LayerPart.Rule(new RuleChange.CantAttack()));
                if (clause.EndsWith("block", StringComparison.Ordinal)) parts.Add(new LayerPart.Rule(new RuleChange.CantBlock()));
            }
            else return null;
        }

        // Only the contributions of this effect survive "all other abilities" (CR 613.1f).
        var hasGrant = parts.Any(part => part is LayerPart.Abilities { Change: AbilityChange.AddAbilities });
        if (!hasTransform || removesOtherAbilities != (hasGrant && parts.Any(IsBlanketRemoval))
            || losesOtherTypes != parts.Any(p => p is LayerPart.Type { Change: TypeChange.CreatureForm { KeepsArtifact: true } })
            || !parts.GroupBy(part => part.GetType()).All(group => group.Key == typeof(LayerPart.Abilities)
                || group.Key == typeof(LayerPart.Rule) || group.Count() == 1
                || group.Key == typeof(LayerPart.Type) && group.Count() == 2
                    && group.First() is LayerPart.Type { Change: TypeChange.RemoveTypes }
                    && group.Last() is LayerPart.Type { Change: TypeChange.AddTypes })
            || parts.OfType<LayerPart.Abilities>().GroupBy(part => part.Change.GetType()).Any(group => group.Count() > 1))
            return null;

        return [.. parts.OrderBy(part => part.Sublayer).ThenBy(part => IsBlanketRemoval(part) ? 0 : 1)];
    }

    private static bool IsBlanketRemoval(LayerPart part) => part is LayerPart.Abilities { Change: AbilityChange.RemoveAllAbilities };

    private static bool ReadAddedGroupType(string clause, List<LayerPart> parts)
    {
        const string others = " in addition to their other ";
        var at = clause.IndexOf(others, StringComparison.Ordinal);
        if (at <= 0 || clause[(at + others.Length)..] is not ("types" or "creature types")) return false;
        var noun = clause[..at];
        if ((noun == "Heroes" ? CardSubtype.Hero : AffectedGroupFamily.SubtypeByPlural(noun)) is not { } type
            || !CreatureTypes.IsCreatureType(type) || StaticBaseAndTypeFamily.AddedTypePlural(type) != noun) return false;
        parts.Add(new LayerPart.Type(TypeChange.Add(subtypes: [type])));
        return true;
    }

    private static LayerPart.PtSet? ReadBaseSize(string text)
    {
        var numbers = text.Split('/');
        return numbers is [var power, var toughness] && Number(power, out var p) && Number(toughness, out var t)
            ? new(PtFormula.Of(p, t)) : null;

        static bool Number(string word, out int value) =>
            int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)
            && value.ToString(CultureInfo.InvariantCulture) == word;
    }

    private static bool ReadForm(string words, List<LayerPart> parts)
    {
        if (words is "all creature types" or "every creature type")
        {
            parts.Add(new LayerPart.Type(TypeChange.Add(subtypes: CreatureTypes.AllSubtypes)));
            return true;
        }
        if (words == "legendary")
        {
            parts.Add(new LayerPart.Type(TypeChange.Add(supertypes: [CardSupertype.Legendary])));
            return true;
        }

        var suffix = new[] { AddsColorsAndTypes, AddsTypes, AddsCreatureTypes }
            .FirstOrDefault(suffix => words.EndsWith(suffix, StringComparison.Ordinal));
        if (suffix is not null) words = words[..^suffix.Length];
        if (words.IndexOf(" with " + BaseSize, StringComparison.Ordinal) is >= 0 and var baseAt)
        {
            if (ReadBaseSize(words[(baseAt + (" with " + BaseSize).Length)..]) is not { } size) return false;
            parts.Add(size);
            words = words[..baseAt];
        }

        var article = words.StartsWith("a ", StringComparison.Ordinal) ? 2
            : words.StartsWith("an ", StringComparison.Ordinal) ? 3 : 0;
        words = words[article..];
        var first = words.Split(' ', 2);
        var color = ReadColor(first[0]);
        var hasColor = color.HasValue || first[0] == "colorless";
        if (hasColor)
        {
            if (suffix == AddsColorsAndTypes && !color.HasValue) return false;
            ManaColor[] colors = color is { } named ? [named] : [];
            parts.Add(new LayerPart.Color(suffix == AddsColorsAndTypes ? ColorChange.Add(colors) : ColorChange.Set(colors)));
            words = first.Length == 2 ? first[1] : "";
        }

        if (article == 0) return suffix is null && hasColor && words.Length == 0;
        if (suffix == AddsColorsAndTypes && !hasColor) return false;
        if (words == "artifact" && suffix == AddsTypes)
        {
            parts.Add(new LayerPart.Type(TypeChange.Add(types: [CardType.Artifact])));
            return true;
        }
        var setsCardType = words.EndsWith(" creature", StringComparison.Ordinal);
        if (setsCardType) words = words[..^" creature".Length];
        var keepsArtifact = setsCardType && suffix is null && words.EndsWith(" artifact", StringComparison.Ordinal);
        if (keepsArtifact) words = words[..^" artifact".Length];
        if (ReadCreatureSubtypes(words) is not { Count: > 0 } subtypes) return false;
        if (suffix is null && setsCardType)
        {
            if (subtypes is not [var subtype]) return false;
            parts.Add(new LayerPart.Type(keepsArtifact ? TypeChange.SetArtifactCreatureForm(subtype) : TypeChange.SetCreatureForm(subtype)));
            return true;
        }
        // CR 205.1a,b. A creature subtype by itself leaves the other card types and
        // their subtypes alone. Explicit “creature” above sets the card type too.
        if (suffix is null) parts.Add(new LayerPart.Type(TypeChange.Remove(subtypes: CreatureTypes.AllSubtypes)));
        parts.Add(new LayerPart.Type(TypeChange.Add(types: setsCardType ? [CardType.Creature] : [], subtypes: subtypes)));
        return true;
    }

    internal static List<CardSubtype>? ReadCreatureSubtypes(string words)
    {
        List<CardSubtype> subtypes = [];
        for (var remaining = words; remaining.Length > 0;)
        {
            var end = remaining.Length;
            while (!TryCreatureType(remaining[..end], out _) && (end = remaining.LastIndexOf(' ', end - 1)) > 0) { }
            if (end <= 0 || !TryCreatureType(remaining[..end], out var subtype) || subtypes.Contains(subtype)) return null;
            subtypes.Add(subtype);
            remaining = end == remaining.Length ? "" : remaining[(end + 1)..];
        }
        return subtypes;
    }

    private static bool TryCreatureType(string word, out CardSubtype subtype) =>
        SubtypeNames.TryParse(word, out subtype) && CreatureTypes.IsCreatureType(subtype)
        && SubtypeNames.Printed(subtype) == word;

    private static ManaColor? ReadColor(string word) => word switch
    {
        "white" => ManaColor.White,
        "blue" => ManaColor.Blue,
        "black" => ManaColor.Black,
        "red" => ManaColor.Red,
        "green" => ManaColor.Green,
        _ => null,
    };

    internal static string? TransformPartSource(LayerPart part) => part switch
    {
        LayerPart.PtSet { Formula: { Power.Fixed: { } p, Toughness.Fixed: { } t } } =>
            $"new LayerPart.PtSet(PtFormula.Of({DefinitionLiterals.Number(p)}, {DefinitionLiterals.Number(t)}))",
        LayerPart.PtModify { Delta: { Power.Fixed: { } p, Toughness.Fixed: { } t } } =>
            $"new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(p)}, {DefinitionLiterals.Number(t)}))",
        LayerPart.Abilities { Change: AbilityChange.RemoveAllAbilities } =>
            "new LayerPart.Abilities(AbilityChange.RemoveAll)",
        LayerPart.Abilities { Change: AbilityChange.RemoveKeywordAbility loss } =>
            $"new LayerPart.Abilities(AbilityChange.RemoveKeyword({DefinitionLiterals.Literal(loss.Keyword)}))",
        LayerPart.Abilities { Change: AbilityChange.AddAbilities grant } when grant.Added.All(a => a is AbilityDef.Keyword { Value: null }) =>
            $"new LayerPart.Abilities(AbilityChange.AddKeywords({string.Join(", ", grant.Added.Cast<AbilityDef.Keyword>()
                .Select(keyword => DefinitionLiterals.Literal(keyword.Name)))}))",
        LayerPart.Type { Change: TypeChange.CreatureForm { KeepsArtifact: true } form } =>
            $"new LayerPart.Type(TypeChange.SetArtifactCreatureForm(CardSubtype.{form.Subtype}))",
        LayerPart.Type { Change: TypeChange.CreatureForm form } =>
            $"new LayerPart.Type(TypeChange.SetCreatureForm(CardSubtype.{form.Subtype}))",
        LayerPart.Type { Change: TypeChange.AddTypes added } =>
            $"new LayerPart.Type(TypeChange.Add({TypeArguments(added.Types, added.Subtypes, added.Supertypes)}))",
        LayerPart.Type { Change: TypeChange.RemoveTypes removed } =>
            $"new LayerPart.Type(TypeChange.Remove({TypeArguments(removed.Types, removed.Subtypes, removed.Supertypes)}))",
        LayerPart.Color { Change: ColorChange.SetColors set } =>
            $"new LayerPart.Color(ColorChange.Set({string.Join(", ", set.Colors.Order().Select(color => $"ManaColor.{color}"))}))",
        LayerPart.Color { Change: ColorChange.AddColors add } =>
            $"new LayerPart.Color(ColorChange.Add({string.Join(", ", add.Colors.Order().Select(color => $"ManaColor.{color}"))}))",
        _ => null,
    };

    private static string TypeArguments(IReadOnlyCollection<CardType> types, IEnumerable<CardSubtype> subtypes,
        IReadOnlyCollection<CardSupertype> supertypes) =>
        $"[{string.Join(", ", types.Select(type => $"CardType.{type}"))}], "
        + (subtypes.SequenceEqual(CreatureTypes.AllSubtypes) ? "CreatureTypes.AllSubtypes"
            : $"[{string.Join(", ", subtypes.Select(type => $"CardSubtype.{type}"))}]")
        + $", [{string.Join(", ", supertypes.Select(type => $"CardSupertype.{type}"))}]";

    internal static Selector? AttachedTransformSubject(string line, out string body)
    {
        foreach (var prefix in new[] { "Enchanted creature ", "Equipped creature ", "Enchanted permanent ", CreatureBearer })
            if (line.StartsWith(prefix, StringComparison.Ordinal))
            {
                body = line[prefix.Length..];
                return prefix == CreatureBearer ? Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature)) : Selector.AttachedTo;
            }

        body = "";
        return null;
    }
}
