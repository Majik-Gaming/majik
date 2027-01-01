using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Whole printed abilities that reduce the generic cost of a spell (CR 601.2f).</summary>
public sealed partial class CostModifierFamily : INodeFamily<CostModifierDef>
{
    private const string RepeatedNoun = " spells and ";

    [GeneratedRegex(@"\A(?:(?<filter>[A-Z][A-Za-z ]*) spells you cast(?: (?<power>with power [0-9]+ or greater))? cost|Each spell you cast that's (?<colors>[a-z ]+) costs) \{(?<amount>[1-9][0-9]*)\} less to cast\.\z")]
    private static partial Regex Printed();

    [GeneratedRegex(@"\ASpells you cast of the chosen type cost \{(?<amount>[1-9][0-9]*)\} less to cast\.\z")]
    private static partial Regex OfChosenType();

    [GeneratedRegex(@"\A(?<keyword>[A-Z][a-z]+) costs you pay cost \{(?<amount>[1-9][0-9]*)\} less\.\z")]
    private static partial Regex OfKeywordPrice();

    public string Id => "frame.cost-modifier";
    public NodeKind Kind => NodeKind.Ability;
    public Type NodeType => typeof(CostModifierDef);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 109.5", "CR 118.7", "CR 601.2f", "CR 607.2d", "CR 614.12", "CR 702.41", "CR 702.125"], Item = "Majik-Gaming/majik#5649", Form = ProofForm.PerCardGames,
    };

    public CostModifierDef? Read(Phrase phrase, IGrammar grammar)
    {
        if (ReadClause(phrase.Text) is { } read) return read;
        // "The chosen type" is a link (CR 607.2d): it is a card type only where the card has exactly one
        // line that chooses one. A creature type ("choose a creature type") is another reading.
        return ReadChosenType(phrase.Text) is { } chosen && phrase.Card is { } card
            && PrintedLines.Of(card).Count(line => ReadCardTypeChoice(line.Text) is not null) == 1
                ? chosen : null;
    }

    /// <summary>CR 614.12 — the line that chooses the card type the chosen-type reduction reads.</summary>
    internal static AsEntersChoiceDef? ReadCardTypeChoice(string line) =>
        line == "As this artifact enters, choose artifact, creature, enchantment, instant, or sorcery."
            ? new(Seq.Of(CardType.Artifact, CardType.Creature, CardType.Enchantment, CardType.Instant, CardType.Sorcery),
                "Choose artifact, creature, enchantment, instant, or sorcery.")
            : null;

    internal static CostModifierDef? ReadChosenType(string line)
    {
        var match = OfChosenType().Match(line);
        return match.Success && int.TryParse(match.Groups["amount"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            ? new(ModifierLifetime.Battlefield, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce,
                amount, new CostSpellFilter.ChosenType())
            : null;
    }

    private static CostModifierDef? ReadClause(string line) =>
        ReadSpellReduction(line) ?? OwnSpellCostFamily.One(line) ?? ReadHistory(line) ?? ReadSpellsYouCast(line)
        ?? ReadKeywordPrice(line);

    // CR 118.9, 601.2f: a reduction of one keyword's alternative price, read for every keyword the one price table offers.
    internal static CostModifierDef? ReadKeywordPrice(string line)
    {
        var match = OfKeywordPrice().Match(line);
        return match.Success && Enum.TryParse<AlternativePriceKeyword>(match.Groups["keyword"].Value, out var keyword)
            && TurnCastPrice.Of(keyword) is not null
            && int.TryParse(match.Groups["amount"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
                ? new(ModifierLifetime.Battlefield, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, amount)
                    { PaidPrice = keyword }
                : null;
    }

    /// <summary>
    /// "&lt;Filter&gt; spells you cast cost {N} less to cast." and "Each spell you cast that's &lt;colors&gt; costs {N} less to
    /// cast." (CR 601.2f, 118.7): the whole line, read as the one reduction it prints; the reader the spell-cost-reduction
    /// family reads its lines with, so the words have one parser.
    /// </summary>
    // The frame does not carry a repeated spell noun, so a reader of frames alone could not print the line back.
    private static CostModifierDef? ReadSpellsYouCast(string line) =>
        ReadSpellsYouCast(line, out var repeatsNoun) is { } read && !repeatsNoun ? read : null;

    internal static CostModifierDef? ReadSpellsYouCast(string line, out bool repeatsNoun)
    {
        repeatsNoun = false;
        var match = Printed().Match(line);
        if (!match.Success || !int.TryParse(match.Groups["amount"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
            return null;
        var colors = match.Groups["colors"];
        var words = match.Groups["filter"].Value;
        var power = match.Groups["power"];
        var filter = power.Success
            ? words == "Creature" ? ReadCreaturePower(power.Value) : null
            : ReadSpellNounWords(colors.Success ? colors.Value : words, colors.Success, out repeatsNoun);
        return filter is null ? null : new(ModifierLifetime.Battlefield, AffectedCaster.Controller,
            CostCondition.Always, CostOperation.Reduce, amount, filter) { EachSpell = colors.Success };
    }

    // The factory migration builds each immutable frame once, alongside the other printed wiring.
    internal static CostModifierDef ReadPrinted(int paragraph, string line) =>
        (ReadClause(line) ?? throw new InvalidOperationException($"Unsupported cost modifier: {line}"))
        with { SourceParagraph = new FaceParagraph(paragraph, line) };

    internal static void Materialize(Card card, CostModifierDef frame) =>
        frame.Materialize(new FrameBuildContext(card, faceOrdinal: 0) { SourceParagraph = frame.SourceParagraph });

    private static CostSpellFilter? ParseFilter(string text, bool colorsOnly)
    {
        var join = text.IndexOf(" or ", StringComparison.Ordinal);
        var and = text.IndexOf(" and ", StringComparison.Ordinal);
        if (and >= 0 && (colorsOnly || join >= 0)) return null;
        var usesAnd = and >= 0;
        if (usesAnd) join = and;
        if (join >= 0)
        {
            var left = ReadAtom(text[..join], colorsOnly);
            var right = ParseFilter(text[(join + (usesAnd ? 5 : 4))..], colorsOnly);
            return left is null || right is null or CostSpellFilter.Both ? null : new CostSpellFilter.Either(left, right, usesAnd);
        }
        return ParseIntersection(text, colorsOnly);
    }

    private static CostSpellFilter? ParseIntersection(string text, bool colorsOnly)
    {
        CostSpellFilter? filter = null;
        foreach (var word in text.Split(' '))
        {
            var atom = ReadAtom(word, colorsOnly);
            if (atom is null) return null;
            if (colorsOnly && filter is not null) return null;
            filter = filter is null ? atom : new CostSpellFilter.Both(filter, atom);
        }
        return filter;
    }

    private static CostSpellFilter? ReadAtom(string word, bool colorsOnly)
    {
        var except = !colorsOnly && word.StartsWith("non", StringComparison.OrdinalIgnoreCase);
        var atom = ReadCharacteristic(except ? word[3..] : word, colorsOnly);
        return except && atom is not null ? new CostSpellFilter.Except(atom) : atom;
    }

    private static CostSpellFilter? ReadCharacteristic(string name, bool colorsOnly)
    {
        if (Enum.TryParse<ManaColor>(name, ignoreCase: true, out var color) && Enum.IsDefined(color)
            && color != ManaColor.Generic)
            return new CostSpellFilter.Color(color);
        if (colorsOnly) return null;
        if (Enum.TryParse<CardType>(name, ignoreCase: true, out var type) && Enum.IsDefined(type))
            return new CostSpellFilter.Type(type);
        return Enum.TryParse<CardSubtype>(name, ignoreCase: true, out var subtype) && Enum.IsDefined(subtype)
            ? new CostSpellFilter.Subtype(subtype) : null;
    }

    public string Render(CostModifierDef node, IRenderer renderer)
    {
        if (node is { Lifetime: ModifierLifetime.Battlefield, Caster: AffectedCaster.Controller, Condition: CostCondition.Always,
                Operation: CostOperation.Reduce, Filter: null, Amount: null, Generic: > 0, PaidPrice: { } price })
            return FormattableString.Invariant($"{price} costs you pay cost {{{node.Generic}}} less.");
        if (node is { Lifetime: ModifierLifetime.ThisSpell, Amount: null } && OwnSpellCostFamily.PrintClause(node) is { } own)
            return own;
        if (node is { Lifetime: ModifierLifetime.Battlefield, Caster: AffectedCaster.Any,
            Condition: CostCondition.OutsideCastersTurn, Operation: CostOperation.Increase, Filter: null, Generic: > 0 })
            return FormattableString.Invariant($"Each spell costs {{{node.Generic}}} more to cast except during its controller's turn.");
        if (RenderHistory(node) is { } history) return history;
        if (node is { Lifetime: ModifierLifetime.ThisSpell, Amount: not null })
        {
            if (node.Amount is CostZoneAmount { Zone: ZoneType.Battlefield, AtLeast: null } board)
                return RenderSpellReduction(node, board);
        }
        if (node is not { Lifetime: ModifierLifetime.Battlefield, Caster: AffectedCaster.Controller,
                Condition: CostCondition.Always, Operation: CostOperation.Reduce, Filter: { } filter, Generic: > 0 })
            throw new InvalidOperationException($"Unsupported cost modifier: {node}");
        if (filter is CostSpellFilter.ChosenType)
            return $"Spells you cast of the chosen type cost {{{node.Generic.ToString(CultureInfo.InvariantCulture)}}} less to cast.";
        return RenderSpellsYouCast(node);
    }

    /// <summary>The line of a reduction, with the spelling supplied by the whole-line reading.</summary>
    internal static string RenderSpellsYouCast(CostModifierDef node, bool repeatsNoun = false)
    {
        if (node is not { Lifetime: ModifierLifetime.Battlefield, Caster: AffectedCaster.Controller,
                Condition: CostCondition.Always, Operation: CostOperation.Reduce, Filter: { } filter, Generic: > 0 })
            throw new InvalidOperationException($"Unsupported cost modifier: {node}");
        var words = PrintSpellNounWords(filter, repeatsNoun);
        var prefix = node.EachSpell ? $"Each spell you cast that's {words} costs"
            : filter is CostSpellFilter.CreaturePower power
                ? $"Creature spells you cast {PermanentPhrase.PowerWords(power.Bound)} cost"
                : $"{char.ToUpperInvariant(words[0])}{words[1..]} spells you cast cost";
        return $"{prefix} {{{node.Generic.ToString(CultureInfo.InvariantCulture)}}} less to cast.";
    }

    /// <summary>The filter a family's parameters name, without repeated spell nouns.</summary>
    internal static CostSpellFilter? ReadFilterWords(string words, bool eachSpell) =>
        !eachSpell && words.StartsWith("creature with power ", StringComparison.Ordinal)
            ? ReadCreaturePower(words["creature ".Length..])
            : ParseFilter(words, colorsOnly: eachSpell);

    // CR 105.2, 205.3, 601.2f: the two kinds name one union and one reduction.
    internal static CostSpellFilter? ReadSpellNounWords(string words, bool eachSpell, out bool repeatsNoun)
    {
        var join = words.IndexOf(RepeatedNoun, StringComparison.Ordinal);
        repeatsNoun = join >= 0;
        if (!repeatsNoun) return ReadFilterWords(words, eachSpell);
        if (eachSpell) return null;

        var left = ReadAtom(words[..join], colorsOnly: false);
        var right = ReadAtom(words[(join + RepeatedNoun.Length)..], colorsOnly: false);
        return (left, right) switch
        {
            (CostSpellFilter.Subtype, CostSpellFilter.Subtype)
                or (CostSpellFilter.Color { Value: not ManaColor.Colorless }, CostSpellFilter.Color { Value: not ManaColor.Colorless }) =>
                new CostSpellFilter.Either(left, right, UsesAnd: true),
            _ => null,
        };
    }

    internal static string PrintSpellNounWords(CostSpellFilter filter, bool repeatsNoun) =>
        repeatsNoun && filter is CostSpellFilter.Either pair
            ? $"{Print(pair.Left)}{RepeatedNoun}{Print(pair.Right)}"
            : Print(filter);

    /// <summary>The kind of card before the word "card" in "a basic land card", "a historic permanent card", "a blue or red
    /// creature card": the words of <see cref="ReadFilterWords"/> and those only a card noun has, a supertype (CR 205.4),
    /// "permanent" (CR 110.4a), "historic" (CR 700.6) and a color count (CR 105.2). Null unless <see cref="Print"/> writes
    /// the same words back, so no word is dropped or respelled. A cost line reads none of the extra words.</summary>
    internal static CostSpellFilter? ReadCardWords(string words)
    {
        // "blue or red creature": the two colors are one choice, and the rest of the noun belongs to both.
        var parts = words.Split(' ');
        var read = parts is [var first, "or", var second, .. var rest] && rest.Length > 0
            && Color(first) is { } left && Color(second) is { } right && ReadCardNoun(string.Join(' ', rest)) is { } noun
                ? new CostSpellFilter.Both(new CostSpellFilter.Either(left, right, false), noun)
                : ReadCardNoun(words);
        return read is not null && Print(read) == words ? read : null;

        static CostSpellFilter? Color(string word) => ReadCharacteristic(word, colorsOnly: true);
    }

    private static CostSpellFilter? ReadCardNoun(string words)
    {
        var join = words.IndexOf(" or ", StringComparison.Ordinal);
        if (join >= 0)
        {
            return ReadCardNoun(words[..join]) is { } left && ReadCardNoun(words[(join + 4)..]) is { } right
                and not CostSpellFilter.Either ? new CostSpellFilter.Either(left, right, false) : null;
        }

        CostSpellFilter? filter = null;
        foreach (var word in words.Split(' '))
        {
            var atom = word switch
            {
                "permanent" => new CostSpellFilter.PermanentCard(),
                HistoricNoun.Word => new CostSpellFilter.Historic(),
                "multicolored" => new CostSpellFilter.Multicolored(),
                "monocolored" => new CostSpellFilter.Monocolored(),
                "basic" => new CostSpellFilter.Supertype(CardSupertype.Basic),
                "legendary" => new CostSpellFilter.Supertype(CardSupertype.Legendary),
                "snow" => new CostSpellFilter.Supertype(CardSupertype.Snow),
                _ => ReadAtom(word, colorsOnly: false),
            };
            if (atom is null) return null;
            filter = filter is null ? atom : new CostSpellFilter.Both(filter, atom);
        }

        return filter;
    }

    private static CostSpellFilter? ReadCreaturePower(string words) =>
        PermanentPhrase.ReadPower(words) is ObjectFilter.PowerCompared { AtLeast: true } power
            ? new CostSpellFilter.CreaturePower(power)
            : null;

    internal static string Print(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Type type => type.Value.ToString().ToLowerInvariant(),
        CostSpellFilter.CreaturePower power => $"creature {PermanentPhrase.PowerWords(power.Bound)}",
        CostSpellFilter.Subtype subtype => subtype.Value.ToString(),
        CostSpellFilter.Color color => color.Value.ToString().ToLowerInvariant(),
        CostSpellFilter.Supertype supertype => supertype.Value.ToString().ToLowerInvariant(),
        CostSpellFilter.Multicolored => "multicolored",
        CostSpellFilter.Monocolored => "monocolored",
        CostSpellFilter.Historic => HistoricNoun.Word,
        CostSpellFilter.PermanentCard => "permanent",
        CostSpellFilter.Keyword keyword => $"with {keyword.Required.Keyword}",
        CostSpellFilter.Except exception => "non" + Print(exception.Filter),
        CostSpellFilter.Both both => $"{Print(both.Left)} {Print(both.Right)}",
        CostSpellFilter.Either either => $"{Print(either.Left)} {(either.UsesAnd ? "and" : "or")} {Print(either.Right)}",
        _ => throw new InvalidOperationException($"Unsupported spell filter: {filter}"),
    };
}
