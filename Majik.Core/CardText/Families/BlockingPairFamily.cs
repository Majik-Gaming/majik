using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A restriction between one attacker and one blocker, printed on a creature as its own static ability (CR 509.1b, 604.1,
/// 611.3a): "This creature can't be blocked by [creatures that match]", "... can't be blocked except by [them]", "... can't
/// block [them]", "... can't block or be blocked by [them]", and "Creatures with power less than (greater than) this
/// creature's power can't block it". One data rule (<see cref="Layers.RuleChange.ForbidsBlock"/>) stands for every one of them,
/// and the block legality check reads it once for each pair of attacker and blocker (<see cref="Combat.BlockLegality"/>).
/// <para>The reading. The subject is the card's own name or "this creature". The group is read by
/// <see cref="AffectedGroupFamily"/> (colors, artifact and other card types, creature types, "creatures with power 2 or less",
/// "creatures with flying", "creature tokens"), with the groups of a printed "or" and "and/or" joined, and "creatures with
/// greater power" read as the creatures with more power than the source. A group the reader cannot read leaves the line
/// unread, and so does a group with "you control", "other" or a "no name" or toughness test the engine has no filter for yet;
/// so does a condition ("as long as"), a count ("by more than one creature") or a sectioned line.</para>
/// <para>The rule is an ability of the creature, so it goes with the ability (CR 613.1f) and is off while the creature is face
/// down (CR 708.2a), and a copy of the creature has it (CR 707.2). It is judged as blockers are declared and never again
/// (CR 509.1b, 509.1h): a creature already blocking stays blocking when it later would not be able to. The filter reads the
/// other creature as it is then (CR 613.4), a land animated into a creature included (CR 506.4, 509.1a), a face-down creature
/// as the colorless, nameless 2/2 it is (CR 708.2a). Restrictions intersect with every other one, flying and protection
/// included. A restriction of a creature one player controls is read against the creatures of the player it is attacking
/// (CR 506.2) at each seat (CR 802.4).</para>
/// </summary>
public sealed class BlockingPairFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "blocking-pair";

    private const string By = " can't be blocked by ";
    private const string Except = " can't be blocked except by ";
    private const string Block = " can't block ";
    private const string Both = " can't block or be blocked by ";
    private const string LowerPrefix = "Creatures with power less than ";
    private const string HigherPrefix = "Creatures with power greater than ";
    private const string PowerSuffix = "'s power can't block it.";

    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);

    /// <summary>"Creatures with greater power", the pool's printed form of "with more power than its power".</summary>
    private const string GreaterPower = "creatures with greater power";

    private static readonly Regex ColorPair = new(@"^(white|blue|black|red|green) and/or (white|blue|black|red|green) creatures$",
        RegexOptions.CultureInvariant);

    private static readonly Regex KeywordPair = new(@"^creatures with (\w+) or (\w+)$", RegexOptions.CultureInvariant);

    public BlockingPairFamily() : base(FamilyName, "CR 509.1b", "CR 509.1h", "CR 604.1", "CR 611.3a", "CR 613.1f", "CR 707.2", "CR 400.7")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#6138",
            Exclusions = [new(Scenario.Replacement, "CR 509.1b, 614.1: checking a declaration is a rules check with no event to replace")],
        };
    }

    /// <summary>One face of a creature card: a Vehicle, a double-faced card and a face of one are not read.</summary>
    internal static bool CanRead(CardEntity card) =>
        LineText.HasOneFace(card) && card.Faces.Count == 0 && LineText.IsA(card, "Creature");

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains('.') || !CanRead(card)) return null;
        var bare = LineText.Bare(text);
        if (!bare.EndsWith('.')) return null;
        return Parse(bare, card);
    }

    private static LineReading? Parse(string bare, CardEntity card)
    {
        if (bare.StartsWith(LowerPrefix, StringComparison.Ordinal) && bare.EndsWith(PowerSuffix, StringComparison.Ordinal))
            return Comparison("lower", bare[LowerPrefix.Length..^PowerSuffix.Length], card);
        if (bare.StartsWith(HigherPrefix, StringComparison.Ordinal) && bare.EndsWith(PowerSuffix, StringComparison.Ordinal))
            return Comparison("higher", bare[HigherPrefix.Length..^PowerSuffix.Length], card);

        foreach (var (kind, marker) in new[] { ("both", Both), ("except", Except), ("by", By), ("block", Block) })
        {
            var at = bare.IndexOf(marker, StringComparison.Ordinal);
            if (at <= 0) continue;
            var self = bare[..at];
            if (Normalised(self, card) != OwnName) continue;
            var phrase = bare[(at + marker.Length)..^1];
            return Group(phrase, card) is null || Reserved(phrase) ? null : new(FamilyName, $"{kind};{phrase}", Self: self);
        }
        return null;
    }

    private static LineReading? Comparison(string kind, string self, CardEntity card) =>
        Normalised(self, card) == OwnName ? new(FamilyName, kind, Self: self) : null;

    /// <summary>The words of a group that say another thing: the controller or the other creatures, which a rule on one
    /// creature does not read, and the shapes of the "alone", "unless" and counting lines.</summary>
    private static bool Reserved(string phrase) =>
        phrase.Contains(" you control", StringComparison.Ordinal) || phrase.StartsWith("other ", StringComparison.Ordinal)
        || phrase.Contains("alone", StringComparison.Ordinal) || phrase.Contains("unless", StringComparison.Ordinal)
        || phrase.Contains(" or more", StringComparison.Ordinal);

    /// <summary>The creatures a printed phrase names, or null when it is not one this family reads.</summary>
    internal static ObjectFilter? Group(string phrase, CardEntity? card)
    {
        if (phrase == GreaterPower) return Creature & ObjectFilter.PowerGreaterThanSource;
        if (ReadGroup(phrase, card) is { } whole) return whole;
        if (ColorPair.Match(phrase) is { Success: true } colors)
            return Join([colors.Groups[1].Value + " creatures", colors.Groups[2].Value + " creatures"], card);
        if (KeywordPair.Match(phrase) is { Success: true } keywords)
            return Join([$"creatures with {keywords.Groups[1].Value}", $"creatures with {keywords.Groups[2].Value}"], card);
        return phrase.Contains(" and/or ", StringComparison.Ordinal) ? Join(phrase.Split(" and/or "), card) : null;
    }

    /// <summary>The same opposing filter on a static group or host line. Here the text can also name a controller.</summary>
    internal static ObjectFilter? DeclarationGroup(string phrase)
    {
        if (AffectedGroupFamily.ReadDeclarationGroup(phrase) is { } group
            && AffectedGroupFamily.PrintDeclarationGroup(group.Filter) == phrase)
            return group.Filter;
        if (phrase.Contains(" or ", StringComparison.Ordinal) && phrase.Split(" or ") is [var left, var right]
            && AffectedGroupFamily.SubtypeByPlural(left) is { } first && AffectedGroupFamily.SubtypeByPlural(right) is { } second)
            return ObjectFilter.Is(first) | ObjectFilter.Is(second);
        return Reserved(phrase) ? null : Group(phrase, null);
    }

    private static ObjectFilter? Join(IEnumerable<string> phrases, CardEntity? card)
    {
        ObjectFilter? any = null;
        foreach (var phrase in phrases)
        {
            if (ReadGroup(phrase, card) is not { } filter) return null;
            any = any is null ? filter : any | filter;
        }
        return any;
    }

    // The one reading of a group (AffectedGroupFamily): "all" is the word that makes a bare plural a group, and a group that has
    // it does not print it here.
    private static ObjectFilter? ReadGroup(string phrase, CardEntity? card)
    {
        var grammar = Grammar.Engine.Start(card);
        foreach (var words in new[] { phrase, "all " + phrase })
        {
            if (grammar.Read<Affected.Each>(NodeKind.Filter, new Phrase(words, card)) is
                { Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield } selector, Distributive: false } group
                && Printable(group, selector.Filter, phrase, grammar))
                return selector.Filter;
        }
        return null;
    }

    // The group renders back to the words it was read from, so no word was dropped or widened.
    private static bool Printable(Affected.Each group, ObjectFilter filter, string phrase, Grammar.Session session)
    {
        try
        {
            var written = session.Render(NodeKind.Filter, group);
            return written == phrase || written == "all " + phrase;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>The rules this reading stands for, as frames of the creature: one, or two for "can't block or be blocked by".</summary>
    internal static IReadOnlyList<FrameDef>? Frames(LineReading reading, CardEntity? card = null)
    {
        if (reading.Family != FamilyName) return null;
        switch (reading.Parameters)
        {
            case "lower":
                return [RuleEffects.CantBeBlockedBy(Selector.Source, Creature & ObjectFilter.PowerLessThanSource)];
            case "higher":
                return [RuleEffects.CantBeBlockedBy(Selector.Source, Creature & ObjectFilter.PowerGreaterThanSource)];
        }
        var split = reading.Parameters.IndexOf(';');
        if (split <= 0 || Group(reading.Parameters[(split + 1)..], card) is not { } filter) return null;
        return reading.Parameters[..split] switch
        {
            "by" => [RuleEffects.CantBeBlockedBy(Selector.Source, filter)],
            "except" => [RuleEffects.CantBeBlockedExceptBy(Selector.Source, filter)],
            "block" => [RuleEffects.CantBlockCreatures(Selector.Source, filter)],
            "both" => [RuleEffects.CantBlockCreatures(Selector.Source, filter), RuleEffects.CantBeBlockedBy(Selector.Source, filter)],
            _ => null,
        };
    }

    /// <summary>The reading's frames as the abilities of a definition (#4625): the same records the text binder
    /// gives a card, so a generated card and a card built from its text play alike.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frames(reading) is { } frames ? new Seq<AbilityDef>(frames) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is RuleEffects.BlockPairRule pair ? WritePair(pair, Selector.Source, "Selector.Source", cardName) : null;

    internal static AbilitySourceCall? WritePair(RuleEffects.BlockPairRule pair, Selector selector, string selectorSource, string cardName)
    {
        if (pair.Definition is not { Parts: [LayerPart.Rule { Change: RuleChange.ForbidsBlock(var side, var other) }] } definition
            || definition.Affects != selector) return null;
        // "Except by" is the complement (CR 509.1b): the builder writes the filter the line names.
        var (method, named, frame) = side == BlockSide.Blocker
            ? (nameof(RuleEffects.CantBlockCreatures), other, RuleEffects.CantBlockCreatures(selector, other))
            : other is ObjectFilter.Not(var excepted)
                ? (nameof(RuleEffects.CantBeBlockedExceptBy), excepted, RuleEffects.CantBeBlockedExceptBy(selector, excepted))
                : (nameof(RuleEffects.CantBeBlockedBy), other, RuleEffects.CantBeBlockedBy(selector, other));
        // The whole rule: another subject or lifetime is not this family's frame.
        if (((RuleEffects.BlockPairRule)frame).Definition != definition) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var filter = selector == Selector.Source ? writer.Filter(named) : TargetSpecSource.WriteFilter(named);
        if (filter is null) return null;
        writer.Namespaces.UnionWith(["Majik.Core.Effects", "Majik.Core.Targeting"]);
        if (selector != Selector.Source)
        {
            writer.Namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.ValueObjects"]);
            if (selectorSource.Contains("CounterType.", StringComparison.Ordinal) || filter.Contains("CounterType.", StringComparison.Ordinal))
                writer.Namespaces.Add("Majik.Core.Counters");
        }
        return AbilitySourceCall.Needing($"WithAbility(RuleEffects.{method}({selectorSource}, {filter}))", [.. writer.Namespaces]);
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Self is not { Length: > 0 } self || self == OwnName) return null;
        switch (reading.Parameters)
        {
            case "lower": return $"{LowerPrefix}{self}{PowerSuffix}";
            case "higher": return $"{HigherPrefix}{self}{PowerSuffix}";
        }
        var split = reading.Parameters.IndexOf(';');
        if (split <= 0) return null;
        var phrase = reading.Parameters[(split + 1)..];
        if (Group(phrase, null) is null && Group(phrase, new CardEntity { Name = "Fixture", TypeLine = "Creature" }) is null) return null;
        return reading.Parameters[..split] switch
        {
            "by" => $"{self}{By}{phrase}.",
            "except" => $"{self}{Except}{phrase}.",
            "block" => $"{self}{Block}{phrase}.",
            "both" => $"{self}{Both}{phrase}.",
            _ => null,
        };
    }

    protected override string SelfOf(CardEntity? card) => "This creature";

    /// <summary>The reading of a citation as the card prints it: the card's own line with these parameters, which says how it names
    /// itself.</summary>
    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        var reading = base.UnciteCore(citation, card);
        if (reading is null || card is null) return reading;
        return ReadDistinctPrintedLines(card).FirstOrDefault(found => found.Parameters == reading.Parameters);
    }

    /// <summary>Gives the printed lines of a card built from its text to the permanent, as its own static abilities.</summary>
    internal static void Bind(ICard card, CardEntity entity, ContinuousEffectsService? effects)
    {
        if (effects is null || card is not Permanent permanent || entity.OracleText is not { } text
            || !text.Contains("can't block", StringComparison.Ordinal) && !text.Contains("can't be blocked", StringComparison.Ordinal)) return;

        var family = new BlockingPairFamily();
        foreach (var line in PrintedLines.Of(entity).Skip(1))
        {
            if (family.Read(entity, line) is not { } reading) continue;
            Give(reading, entity, permanent, effects, line.Number, line.Text);
        }
    }

    /// <summary>Makes the rules a reading stands for the creature's own static abilities, from the printed line.</summary>
    internal static void Give(LineReading reading, CardEntity entity, Permanent permanent, ContinuousEffectsService effects,
        int lineNumber, string lineText)
    {
        if (Frames(reading, entity) is not { } frames) return;
        var context = new FrameBuildContext(permanent, faceOrdinal: 0, effects) { SourceParagraph = new FaceParagraph(lineNumber, lineText) };
        foreach (var frame in frames) frame.Materialize(context);
    }
}
