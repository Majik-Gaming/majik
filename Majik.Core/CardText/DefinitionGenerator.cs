using System.Text;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>A rules line of a generated card: its number, what a family read it as and the records it stands for: its
/// abilities, or its contribution to an instant or sorcery's spell ability (#5990), never both.</summary>
public sealed record GeneratedLine(int Line, LineReading Reading, string Citation, Seq<AbilityDef> Abilities, SpellDef? Spell = null);

/// <summary>What the generator writes for one card.</summary>
/// <param name="Card">The card's name in the card data.</param>
/// <param name="ClassName">The name of the class of the generated file.</param>
/// <param name="Definition">The definition the file declares.</param>
/// <param name="Lines">The rules lines, in printed order; empty for a card with no rules text.</param>
public sealed record GeneratedCard(string Card, string ClassName, CardDefinition Definition, IReadOnlyList<GeneratedLine> Lines);

/// <summary>The definition of a card, or why it has none: exactly one of the two is filled.</summary>
public sealed record GenerationResult(GeneratedCard? Card, IReadOnlyList<string> Refusals);

/// <summary>
/// The whole-line part of the definition generator (#4625, line-shape proof design 4.4 and 4.5): the
/// <see cref="CardDefinition"/> of a pool card whose every printed rules line is a whole line that a
/// <see cref="WholeLineFamily"/> reads and has a definition form for, or the reasons it writes none. It reads only
/// the card's row (<see cref="SeedFaces"/> for the characteristics, <see cref="PrintedLines"/> for the lines) and
/// has no reader of its own. The <c>generate-definitions</c> command writes the files; the game path never calls it.
/// </summary>
public static class DefinitionGenerator
{
    /// <summary>The namespace of the generated classes.</summary>
    public const string GeneratedNamespace = "Majik.Core.CardData.Defined.Generated";

    private static readonly Lazy<IReadOnlyList<WholeLineFamily>> Families = new(() =>
        [.. NodeFamilyRegistry.Discover(typeof(DefinitionGenerator).Assembly).OfType<WholeLineFamily>()]);

    /// <summary>The whole-line families of the engine, discovered once, in the registry's order (ordinal by type name).</summary>
    internal static IReadOnlyList<WholeLineFamily> Readers => Families.Value;

    // The engine's top-level type names, each with the card a generated class of that name is for (null for any
    // other type). A generated class takes a name no other type has, and no name of a member of its own.
    private static readonly Lazy<ILookup<string, (Type? Type, string? Card)>> Taken = new(() =>
        typeof(DefinitionGenerator).Assembly.GetTypes().Where(t => !t.IsNested)
            .Select(t => (Name: t.Name.Split('`')[0], Type: (Type?)t, Card: CardOfGenerated(t)))
            .Concat([(Name: "CardName", Type: null, Card: null), (Name: "Definition", Type: null, Card: null)])
            .ToLookup(t => t.Name, t => (t.Type, t.Card), StringComparer.OrdinalIgnoreCase));

    // The cards that have a generated class in this build.
    private static readonly Lazy<IReadOnlySet<string>> Generated = new(() =>
        Taken.Value.SelectMany(g => g).Select(entry => entry.Card).OfType<string>().ToHashSet(StringComparer.Ordinal));

    /// <summary>The name of the card a class of the generated namespace is for; null for any other type.</summary>
    public static string? CardOfGenerated(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.Namespace == GeneratedNamespace ? type.GetField("CardName")?.GetRawConstantValue() as string : null;
    }

    /// <summary>The class name of a card's file: its name folded to ASCII letters and digits in Pascal case.</summary>
    public static string ClassName(string card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var name = new StringBuilder(card.Length);
        var wordStart = true;
        foreach (var c in card.Replace("Æ", "Ae", StringComparison.Ordinal).Replace("æ", "ae", StringComparison.Ordinal)
                     .Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                name.Append(wordStart ? char.ToUpperInvariant(c) : c);
                wordStart = false;
            }
            // An apostrophe, a period and an accent are inside a word ("Gin'tak", "A.I.M."): they end none.
            else if (c is not ('\'' or '’' or '.')
                && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                wordStart = true;
            }
        }
        return name.Length > 0 && char.IsAsciiDigit(name[0]) ? "Card" + name : name.ToString();
    }

    /// <summary>The definition of a card of the card data, or why the generator writes none.</summary>
    public static GenerationResult Generate(CardEntity row)
    {
        var result = Generate(row, replacing: null, Families.Value);
        if (result.Card is null && (result.Refusals.Count == 0 || result.Refusals.Any(string.IsNullOrWhiteSpace)))
            throw new InvalidOperationException($"{row.Name}: the definition generator refused the card without a reason.");
        return result;
    }

    /// <summary>Whether generation would succeed after removing the card's hand-written registration.</summary>
    internal static bool CanGenerateReplacing(CardEntity row, Type registration) =>
        GenerateReplacing(row, registration).Card is not null;

    /// <summary>What the generator would make of the card after removing its hand-written registration.</summary>
    internal static GenerationResult GenerateReplacing(CardEntity row, Type registration) =>
        Generate(row, registration, Families.Value);

    /// <summary>The definition of a card as the given families read it (a test passes its own); the engine's are
    /// <see cref="Readers"/>.</summary>
    internal static GenerationResult Generate(CardEntity row, IReadOnlyList<WholeLineFamily> families) =>
        Generate(row, replacing: null, families);

    private static GenerationResult Generate(CardEntity row, Type? replacing, IReadOnlyList<WholeLineFamily> families)
    {
        ArgumentNullException.ThrowIfNull(row);
        using var cache = LineReadingCache.Enter();
        var adventurer = row is { Layout: "adventure", Faces.Count: 2 };
        var split = SplitCards.IsOrdinarySpellPair(row);
        if (!adventurer && !split && row.Layout is not ("normal" or "saga" or "class"))
            return Refuse($"layout {row.Layout ?? "(missing)"} is not generated");
        if (!adventurer && !split && (row.Faces.Count != 0 || row.TypeLine.Contains("//", StringComparison.Ordinal)))
            return Refuse("a multi-faced row is not generated");
        if (replacing is null && EmbeddedCardRepository.HasFactory(row.Name) && !Generated.Value.Contains(row.Name))
            return Refuse("it already has a factory or a hand-written definition");

        // Only a family that reads a face alone reads a line of an adventurer card for its definition.
        if (adventurer) families = [.. families.Where(f => f.ReadsFacesAlone)];
        if (split) families = [.. families.Where(f => f.ReadsOrdinarySplitSpells)];
        var reasons = new List<string>();
        var lines = new List<(GeneratedLine Line, string? Face)>();
        // A Class is read by its sections, never line by line (CR 717.3).
        if (row.Layout == "class") lines.AddRange(ClassSectionSource.Lines(row, reasons).Select(line => (line, (string?)null)));
        else foreach (var line in PrintedLines.Of(row).Where(l => l.Number > 0))
            if (Read(row, line, reasons, families) is { } read) lines.Add((read, line.Face));
        // CR 722.2 — one symbol for each number, holding every line under it.
        StationSections.Of(row, out var misfit);
        if (misfit is not null) reasons.Add(misfit);
        JoinStationSymbols(lines);
        // CR 607.2a: what one line reads, another must have recorded.
        if (reasons.Count == 0 && ExileLinkage.IsRead(row) && !ExileLinkage.Records(lines.SelectMany(l => l.Line.Abilities)))
            reasons.Add("a line reads the exiled card, and no line of it records one");

        var className = ClassName(row.Name);
        // A factory shared by several cards still needs its type after one registration is removed.
        var removedType = replacing?.GetCustomAttributes(typeof(CardNameAttribute), false).Length == 1 ? replacing : null;
        if (className.Length == 0 || Taken.Value[className].Any(entry =>
                entry.Card != row.Name && (removedType is null || entry.Type != removedType)))
            reasons.Add($"its class name '{className}' is another type's");

        // Each face is built from its own characteristics and lines (CR 709.3, 716.2b, 721.2b).
        var faces = adventurer || split
            ? row.Faces.Select(f => (Row: LineText.IndividualFace(f),
                Lines: lines.Where(l => l.Face == f.Name).Select(l => l.Line).ToList())).ToList()
            : [(Row: row, Lines: lines.Select(l => l.Line).ToList())];
        var built = new List<CardDefinition>();
        foreach (var (faceRow, faceLines) in faces)
            if (Face(faceRow, faceLines, families, reasons) is { } face) built.Add(face);
        if (reasons.Count > 0) return new(null, reasons);
        if (adventurer && built[1].Faces[0].Spell is null)
            return Refuse($"the inset {row.Faces[1].Name} has no spell ability");
        if (split && built.FirstOrDefault(face => face.Faces[0].Spell is null) is { } missing)
            return Refuse($"the half {missing.Name} has no spell ability");

        var definition = adventurer ? CardDefinition.Adventurer(row.Name, built[0], built[1])
            : split ? CardDefinition.Split(row.Name, built[0], built[1])
            : built[0];
        // A keyword that is more than a marker, or a frame the builder cannot make, is found here and never in a game.
        try
        {
            DefinitionBuild.Build(definition, GameBuilder.BuildTemplate(null, "generator", new GameOptions()).Seat);
        }
        catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return Refuse($"the definition builder refuses it: {e.Message}");
        }
        return new(new(row.Name, className, definition, [.. lines.Select(l => l.Line)]), []);
    }

    // One face: its characteristics, its abilities in printed order and its spell ability; null, with the reason added.
    private static CardDefinition? Face(
        CardEntity row, IReadOnlyList<GeneratedLine> lines, IReadOnlyList<WholeLineFamily> families, List<string> reasons)
    {
        // A face has one spell ability: its paragraphs, in printed order (CR 608.2c).
        var spells = lines.Where(l => l.Spell is not null).ToList();
        var spell = spells.Count == 1 ? spells[0].Spell : null;
        if (spells.Count > 1)
        {
            spell = (lines is [var first, var second] ? ComposeSpellParagraphs(first.Spell, second.Spell) : null)
                ?? SpellParagraphs.Compose(row, [.. spells.Select(line => (line.Reading, line.Spell!))], families);
            if (spell is null)
                reasons.Add($"line {spells[1].Line}: a second spell ability, after line {spells[0].Line}'s, is not composed in printed order yet");
        }

        var builder = Characteristics(row, lines, reasons);
        if (builder is null || reasons.Count > 0) return null;

        foreach (var ability in lines.SelectMany(l => l.Abilities)) builder.WithAbility(ability);
        if (spell is not null) builder.WithSpell(spell);
        var definition = builder.Build();
        // A spell ability is the ability of an instant or a sorcery that is followed as the spell resolves (CR 113.3a).
        if (spell is not null && !definition.Faces[0].Printed.Types.Any(t => t is CardType.Instant or CardType.Sorcery))
        {
            reasons.Add($"line {spells[0].Line} is a spell ability, and the card is not an instant or a sorcery");
            return null;
        }
        return definition;
    }

    // Keep both printed proofs. The face gets one ordered spell body.
    internal static SpellDef? ComposeSpellParagraphs(SpellDef? first, SpellDef? second) =>
        first is { Targets.Count: 0, Kicked: null } && second is { Targets.Count: 0, Kicked: null }
        && (AdditionalLandPlaySpellFamily.CanPrecedeTrailingDraw(first.Effect, second.Effect)
            || OrderedCreatureDrawLifeGainFamily.CanCompose(first.Effect, second.Effect)
            || OrderedPowerDrawHandCastFamily.CanCompose(first.Effect, second.Effect))
            ? new SpellDef(first.Targets, new EffectDef.Sequence(Seq.Of(first.Effect, second.Effect)))
            : null;

    private static GenerationResult Refuse(string reason) => new(null, [reason]);

    private static void JoinStationSymbols(List<(GeneratedLine Line, string? Face)> lines)
    {
        var first = new Dictionary<int, int>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Line.Abilities is not [StationSymbolDef symbol]) continue;
            if (!first.TryGetValue(symbol.Counters, out var at))
            {
                first[symbol.Counters] = i;
                continue;
            }
            var (head, face) = lines[at];
            var held = (StationSymbolDef)head.Abilities[0];
            var joined = held with { Abilities = new Seq<AbilityDef>(held.Abilities.Concat(symbol.Abilities)) };
            lines[at] = (head with { Abilities = Seq.Of<AbilityDef>(joined) }, face);
            lines[i] = (lines[i].Line with { Abilities = Seq<AbilityDef>.Empty }, lines[i].Face);
        }
    }

    // The one reading of a line and its definition records; null, with the reason added, when there is none.
    private static GeneratedLine? Read(
        CardEntity row, PrintedLine line, List<string> reasons, IReadOnlyList<WholeLineFamily> families)
    {
        var found = families
            .Select(f => (Family: f, Reading: f.Read(row, line)))
            .Where(r => r.Reading is not null)
            .ToList();
        var number = line.Face is null ? $"line {line.Number}" : $"line {line.Number} ({line.Face})";
        if (found.Count == 0)
        {
            var why = families.Select(f => f.Refusal(row, line)).FirstOrDefault(r => r is not null);
            reasons.Add($"{number} is not read whole by any family{(why is null ? "" : ": " + why)}");
            return null;
        }
        var reading = found[0].Reading!;
        if (found.Count > 1 && (SplitCards.IsOrdinarySpellPair(row) || found.Any(r => r.Reading != reading)))
        {
            reasons.Add($"{number} is read two ways ({string.Join(", ", found.Select(r => r.Family.Name))})");
            return null;
        }
        var family = found[0].Family;
        var (abilities, spell) = DefineReading(row, line, family, reading);
        if (abilities.Count == 0 && spell is null)
        {
            reasons.Add($"{number}: the family {family.Name} has no definition form");
            return null;
        }
        return new(line.Number, reading, family.Cite(reading), abilities, spell);
    }

    internal static (Seq<AbilityDef> Abilities, SpellDef? Spell) DefineReading(
        CardEntity row, PrintedLine line, WholeLineFamily family, LineReading reading)
    {
        var abilities = family.DefineOn(row, reading) ?? Seq<AbilityDef>.Empty;
        var spell = family.DefineSpell(reading);
        if (abilities.Count > 0 && ExileLinkage.IsRead(row)) abilities = ExileLinkage.Link(abilities);
        if (abilities.Count > 0 && spell is not null)
            throw new InvalidOperationException(
                $"{row.Name}: line {line.Number}: the family {family.Name} defines both abilities and a spell ability for one reading.");
        return (abilities, spell);
    }

    // Line 0: the card data's characteristics, read as the game reads them (SeedFaces).
    private static CardDefinitionBuilder? Characteristics(CardEntity row, IReadOnlyList<GeneratedLine> lines, List<string> reasons)
    {
        var printed = SeedFaces.Printed(SeedFaces.RowFace(row));
        // CR 205.4f, 704.5k: a rule the supertype carries that no state-based action performs yet.
        if (printed.Supertypes.Contains(CardSupertype.World))
        {
            reasons.Add("the world rule (CR 704.5k) is not performed");
            return null;
        }
        var primary = DeckCardShellBuilder.PickPrimaryType(printed.Types);
        var defining = lines.SelectMany(line => line.Abilities).OfType<FrameDef>().Where(frame => frame.DefinesPowerToughness).ToList();
        // CR 208.2a: the one defining ability supplies exactly the numbers the card prints with a star.
        var hasStars = primary == CardType.Creature && printed.Loyalty is null && defining is [var frame]
            && (frame.DefinesPower || frame.DefinesToughness) && DefinitionBuild.PrintsStarsFor(printed, frame);
        if (!hasStars && !PrintedLines.IsStation(row.OracleText)
            && (row.Power is not null && printed.Power is null || row.Toughness is not null && printed.Toughness is null))
        {
            reasons.Add("its power and toughness are not numbers");
            return null;
        }
        var cost = row.ManaCost ?? "";
        var hasStats = printed.Power is not null || printed.Toughness is not null;
        var plain = !hasStats && printed.Loyalty is null;
        var builder = primary switch
        {
            CardType.Creature when hasStars && printed is { PrintedPower: "*", PrintedToughness: "*" } =>
                CardDefinition.CreatureWithTwoStars(row.Name, cost),
            CardType.Creature when hasStars && printed is { PrintedPower: "*", Toughness: { } number } =>
                CardDefinition.CreatureWithStarPower(row.Name, cost, number),
            CardType.Creature when hasStars =>
                CardDefinition.CreatureWithStarStats(row.Name, cost, printed.PrintedPower!, printed.PrintedToughness!),
            CardType.Creature when printed is { Power: { } power, Toughness: { } toughness, Loyalty: null } =>
                CardDefinition.Creature(row.Name, cost, power, toughness),
            CardType.Planeswalker when printed.Loyalty is { } loyalty && !hasStats =>
                CardDefinition.Planeswalker(row.Name, cost, loyalty),
            CardType.Land when cost.Length == 0 && plain => CardDefinition.Land(row.Name),
            CardType.Instant when plain => CardDefinition.Instant(row.Name, cost),
            CardType.Sorcery when plain => CardDefinition.Sorcery(row.Name, cost),
            CardType.Enchantment when plain => CardDefinition.Enchantment(row.Name, cost),
            CardType.Artifact when plain => CardDefinition.Artifact(row.Name, cost),
            CardType.Artifact when printed is { Power: { } power, Toughness: { } toughness, Loyalty: null }
                && printed.Subtypes.Contains(CardSubtype.Vehicle) => CardDefinition.Vehicle(row.Name, cost, power, toughness),
            _ => null,
        };
        if (builder is null)
        {
            reasons.Add($"the builder has no entry for its characteristics ({row.TypeLine})");
            return null;
        }
        foreach (var type in printed.Types.Where(t => t != primary)) builder.WithType(type);
        foreach (var supertype in printed.Supertypes) builder.WithSupertype(supertype);
        if (printed.Subtypes.Count > 0) builder.WithSubtypes([.. printed.Subtypes]);
        foreach (var color in printed.ColorIndicator) builder.WithColorIndicator(color);
        return builder;
    }
}
