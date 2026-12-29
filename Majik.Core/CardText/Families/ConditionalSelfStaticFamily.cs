using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A creature's own static ability under a condition (CR 604.1, 611.3a), as a whole line of a one-faced creature card:
/// "As long as C, this creature gets +2/+2 and has &lt;keywords&gt; and "&lt;quoted triggered ability&gt;"", or with the
/// condition last, "This creature gets +1/+1 as long as C.". The subject is the card's own name or "this creature". It
/// gives a change of power and toughness with a sign on each number, keywords that work from their marker alone, at most
/// one quoted triggered ability read against the card itself (the card is its bearer), or a combination as printed. It
/// can instead say the card "is a &lt;creature type&gt; with base power and toughness N/M", with keywords, and a quoted
/// activated ability that pumps a group you control, when the line's reminder says it loses all other creature types
/// (CR 205.1a). An ability word before the line has no rules meaning (CR 207.2c); it is kept and printed back. A keyword before a dash
/// ("Max speed") does have one, and its line is not read.
/// <para>The condition is one of the printed conditions (<see cref="ConditionDef"/>) as the selector of the source
/// (<see cref="Selector.SourceMatching"/>): the layers ask it as the first part applies (CR 613.6) and the ability stays
/// while it is false (CR 611.3a). Left unread: any other subject, a condition only a live activation can judge, one about
/// power, toughness, abilities (CR 613.8) or a supertype, one about the ability's own cast or linked cards, and a quote no family
/// reads whole. The line must print back exactly.</para>
/// <para>Parameters: <c>first</c> or <c>last</c> for where the condition is, the change (or "Type N/M" for an animation),
/// the keywords joined by "|", the condition and the quote, joined by ";": <c>first;+2/+2;;you control your commander;</c>.</para>
/// </summary>
public sealed partial class ConditionalSelfStaticFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "conditional-self-static";
    internal const string Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348865910";

    /// <summary>A change of power and toughness alone.</summary>
    public const string Pt = "pt";

    /// <summary>Keywords alone.</summary>
    public const string Keywords = "keywords";

    /// <summary>A change and keywords.</summary>
    public const string PtKeywords = "pt-keywords";

    /// <summary>A quoted triggered ability, with keywords or not.</summary>
    public const string Trigger = "trigger";

    /// <summary>A change and a quoted triggered ability, with keywords or not.</summary>
    public const string PtTrigger = "pt-trigger";

    /// <summary>A creature type and base power and toughness, with keywords and a quoted activated ability.</summary>
    public const string Animation = "animation";

    private const string Is = "is ";
    private const string WithBase = " with base power and toughness ";
    private const string LosesTypes = " loses all other creature types.)";
    private const string First = "first";
    private const string Last = "last";
    private const string AsLongAs = "As long as ";
    private const string Between = " as long as ";
    private const string Gets = "gets ";
    private const string Has = "has ";
    private const string WordDash = " — ";

    [GeneratedRegex(@"^(?<word>[A-Z][A-Za-z0-9' ]*) — ", RegexOptions.CultureInvariant)]
    private static partial Regex AbilityWord();

    [GeneratedRegex(@"^gets (?<power>[+-]\d{1,3})/(?<toughness>[+-]\d{1,3})", RegexOptions.CultureInvariant)]
    private static partial Regex Change();

    [GeneratedRegex(@"^is an? (?<type>[A-Z][a-z]+) with base power and toughness (?<pt>(?<power>\d{1,3})/(?<toughness>\d{1,3}))", RegexOptions.CultureInvariant)]
    private static partial Regex Form();

    [GeneratedRegex(@"^(?<type>[A-Z][a-z]+) (?<power>\d{1,3})/(?<toughness>\d{1,3})$", RegexOptions.CultureInvariant)]
    private static partial Regex CitedForm();

    private const string Comma = "%2C";

    public ConditionalSelfStaticFamily()
        : base(FamilyName, "CR 205.1a", "CR 207.2c", "CR 604.1", "CR 611.3a", "CR 613.1d", "CR 613.1f", "CR 613.4b",
            "CR 613.4c", "CR 613.6")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = Item,
            Partitions = [Pt, Keywords, PtKeywords, Trigger, PtTrigger, Animation],
            Exclusions =
            [
                new ScenarioExclusion(Scenario.Replacement,
                    "CR 611.3a, 614.1: a static change of power, toughness or abilities is not an event; no replacement effect applies to it"),
            ],
        };
    }

    /// <summary>What a reading's parameters hold.</summary>
    internal sealed record Parts(bool ConditionFirst, (int Power, int Toughness)? Change, ImmutableArray<string> Keywords,
        string Condition, string? Quote, (CardSubtype Type, int Power, int Toughness)? Becomes = null,
        string Combat = "", bool Additional = false);

    public static string? PartitionOf(LineReading reading) => Parse(reading.Parameters) switch
    {
        null => null,
        { Becomes: not null } => Animation,
        { Quote: not null, Change: not null } => PtTrigger,
        { Quote: not null } => Trigger,
        { Change: not null, Keywords.IsEmpty: false } => PtKeywords,
        { Change: not null } => Pt,
        _ => Keywords,
    };

    // One face of a creature card: the condition and the quote are read against that card.
    private static bool CanRead(CardEntity card) =>
        LineText.HasOneFace(card) && card.Faces.Count == 0 && LineText.IsA(card, "Creature");

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains(AsLongAs[3..], StringComparison.OrdinalIgnoreCase) || !CanRead(card)) return null;
        var bare = LineText.Bare(text);
        var word = AbilityWord().Match(bare) is { Success: true } labelled ? labelled.Groups["word"].Value : null;
        if (word is not null && TriggeredFrameFamily.IsRestrictingWord(word)) return null;
        var line = word is null ? bare : bare[(word.Length + WordDash.Length)..];
        var reading = line.StartsWith(AsLongAs, StringComparison.Ordinal) ? ReadConditionFirst(line, card) : ReadConditionLast(line, card);
        if (reading is null) return null;
        reading = reading with { Rest = word };
        // "Is a Dragon" replaces the creature types (CR 205.1a); it is read only where the card says so.
        if (Parse(reading.Parameters)?.Becomes is not null && !SaysItLosesOtherTypes(card, bare)) return null;
        // The reading has to print as the line: a list or a quote the rules do not spell so is not read.
        return PrintLine(reading) == bare && Frame(reading, card) is not null ? reading : null;
    }

    private static bool SaysItLosesOtherTypes(CardEntity card, string bare) =>
        card.OracleText?.Split('\n').Any(paragraph => LineText.Bare(paragraph) == bare
            && paragraph.TrimEnd().EndsWith(LosesTypes, StringComparison.Ordinal)) == true;

    private LineReading? ReadConditionFirst(string line, CardEntity card)
    {
        // The condition may itself hold a comma, so each one is tried as the end of it.
        for (var at = line.IndexOf(", ", StringComparison.Ordinal); at > 0; at = line.IndexOf(", ", at + 1, StringComparison.Ordinal))
        {
            var condition = line[AsLongAs.Length..at];
            var body = line[(at + 2)..];
            var subject = body.StartsWith("it has ", StringComparison.Ordinal) && NamedCounterCondition(condition, card) is not null
                ? ("it", body[3..]) : Subject(body, card);
            if (subject is not var (self, grants)) continue;
            return ReadGrants(grants, condition, first: true) is { } parts ? Reading(parts, self) : null;
        }
        return null;
    }

    private LineReading? ReadConditionLast(string line, CardEntity card)
    {
        if (Subject(line, card) is not var (self, rest) || !rest.EndsWith('.')) return null;
        var at = rest.LastIndexOf(Between, StringComparison.Ordinal);
        if (at <= 0) return null;
        var clause = rest[..at];
        return ReadGrants(clause.EndsWith('"') ? clause : clause + ".", rest[(at + Between.Length)..^1], first: false)
            is { Becomes: null } parts ? Reading(parts, self) : null;
    }

    // "<the card> gets …" or "<the card> has …": the printed subject and what follows it, verb included.
    private static (string Self, string Grants)? Subject(string clause, CardEntity card)
    {
        var at = -1;
        foreach (var verb in (ReadOnlySpan<string>)[Gets, Has, Is, "can attack "])
            if (clause.IndexOf(" " + verb, StringComparison.Ordinal) is var found && found >= 0 && (at < 0 || found < at))
                at = found;
        return at > 0 && Normalised(clause[..at], card) == OwnName ? (clause[..at], clause[(at + 1)..]) : null;
    }

    // "gets +N/+M.", "gets +N/+M and has …", "has …" or "is a … with base power and toughness N/M, …"; a list that ends
    // in a quote has no period of its own.
    private static ((int Power, int Toughness)? Change, ImmutableArray<string> Keywords, string? Quote,
        (CardSubtype Type, int Power, int Toughness)? Becomes)? Grants(string grants)
    {
        (int, int)? change = null;
        (CardSubtype, int, int)? becomes = null;
        var list = grants;
        if (grants.StartsWith(Is, StringComparison.Ordinal))
        {
            // The animation gives a quoted activated ability, after the keywords if any.
            if (Form().Match(grants) is not { Success: true } form || CreatureType(form.Groups["type"].Value) is not { } type)
                return null;
            becomes = (type, int.Parse(form.Groups["power"].Value, CultureInfo.InvariantCulture),
                int.Parse(form.Groups["toughness"].Value, CultureInfo.InvariantCulture));
            list = grants[form.Length..];
            var and = list.StartsWith(", ", StringComparison.Ordinal) ? ", " : " and ";
            if (!list.StartsWith(and, StringComparison.Ordinal)) return null;
            list = Has + list[and.Length..];
        }
        else if (grants.StartsWith(Gets, StringComparison.Ordinal))
        {
            if (Change().Match(grants) is not { Success: true } found) return null;
            change = (StaticBonusFamily.Number(found.Groups["power"].Value), StaticBonusFamily.Number(found.Groups["toughness"].Value));
            list = grants[found.Length..];
            if (list == ".") return (change, [], null, null);
            if (!list.StartsWith(" and ", StringComparison.Ordinal)) return null;
            list = list[" and ".Length..];
        }
        if (!list.StartsWith(Has, StringComparison.Ordinal)) return null;
        list = list[Has.Length..];

        string? quote = null;
        var opens = list.IndexOf('"');
        if (opens >= 0)
        {
            if (!list.EndsWith('"') || list.Length - opens < 3) return null;
            quote = list[(opens + 1)..^1];
            list = list[..opens];
        }
        else if (list.EndsWith('.')) list = list[..^1];
        else return null;

        var words = list.Split([", and ", " and ", ", ", " and", ","], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Any(w => !StaticBonusFamily.IsReadKeyword(w)) || words.Distinct(StringComparer.Ordinal).Count() != words.Length
            || words.Length == 0 && quote is null || becomes is not null && quote is null) return null;
        return (change, [.. words], quote, becomes);
    }

    private static CardSubtype? CreatureType(string word) =>
        CreatureTypes.ToSubtype(word) is { } type && CreatureTypes.IsCreatureType(type) && type.ToString() == word
            ? type : null;

    private LineReading Reading(Parts parts, string self) => new(Name, string.Join(';',
        parts.ConditionFirst ? First : Last,
        parts.Becomes is { } b ? FormattableString.Invariant($"{b.Type} {b.Power}/{b.Toughness}")
            : parts.Change is { } c ? $"{(parts.Additional ? Additional : "")}{StaticBonusFamily.Signed(c.Power)}/{StaticBonusFamily.Signed(c.Toughness)}" : "",
        string.Join('|', parts.Keywords) + (parts.Combat.Length == 0 ? "" : "#" + parts.Combat),
        parts.Condition,
        parts.Quote ?? ""), Self: self);

    /// <summary>What a citation's parameters hold, or null when they are not ones this family writes.</summary>
    internal static Parts? Parse(string parameters)
    {
        var terms = parameters.Split(';', 5);
        if (terms is not [var order, var change, var keywords, var condition, var quote] || order is not (First or Last)
            || condition.Length == 0) return null;
        var hash = keywords.IndexOf('#');
        var combat = hash < 0 ? "" : keywords[(hash + 1)..];
        if (hash >= 0 && (quote.Length > 0 || CombatRules(combat) is null)) return null;
        if (hash >= 0) keywords = keywords[..hash];
        var additional = change.StartsWith(Additional, StringComparison.Ordinal);
        if (additional) change = change[Additional.Length..];
        (int, int)? pt = null;
        (CardSubtype, int, int)? becomes = null;
        if (CitedForm().Match(change) is { Success: true } form)
        {
            if (CreatureType(form.Groups["type"].Value) is not { } type || quote.Length == 0 || order != First) return null;
            becomes = (type, int.Parse(form.Groups["power"].Value, CultureInfo.InvariantCulture),
                int.Parse(form.Groups["toughness"].Value, CultureInfo.InvariantCulture));
        }
        else if (change.Length > 0)
        {
            var match = Change().Match(Gets + change);
            if (!match.Success || match.Length != Gets.Length + change.Length) return null;
            pt = (StaticBonusFamily.Number(match.Groups["power"].Value), StaticBonusFamily.Number(match.Groups["toughness"].Value));
        }
        ImmutableArray<string> words = keywords.Length == 0 ? [] : [.. keywords.Split('|')];
        if (words.Any(w => !StaticBonusFamily.IsReadKeyword(w)) || words.Distinct(StringComparer.Ordinal).Count() != words.Length
            || pt is null && words.IsEmpty && quote.Length == 0 && combat.Length == 0) return null;
        return new(order == First, pt, words, condition, quote.Length == 0 ? null : quote, becomes, combat, additional);
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Self is not { Length: > 0 } self || Parse(reading.Parameters) is not { } parts) return null;
        var items = parts.Keywords.ToList();
        if (parts.Quote is { } quoted) items.Add($"\"{quoted}\"");
        if (parts.Becomes is { } b)
        {
            var article = "AEIOU".Contains(b.Type.ToString()[0]) ? "an" : "a";
            items.Insert(0, FormattableString.Invariant($"base power and toughness {b.Power}/{b.Toughness}"));
            var animated = $"{AsLongAs}{parts.Condition}, {self} {Is}{article} {b.Type} with {StaticBonusFamily.List([.. items])}";
            return reading.Rest is { } said ? said + WordDash + animated : animated;
        }
        var has = items.Count == 0 ? null : Has + StaticBonusFamily.List([.. items]);
        // Signs are taken from the citation, so "+0" and "-0" print as they are printed.
        var gets = parts.Change is null ? null : Gets + reading.Parameters.Split(';')[1];
        var grants = gets is null ? has : has is null ? gets : $"{gets} and {has}";
        if (parts.Combat.StartsWith(", and ", StringComparison.Ordinal) && gets is not null && has is not null)
            grants = $"{gets}, {has}";
        grants += parts.Combat;
        var stop = parts.Quote is null ? "." : "";
        var line = parts.ConditionFirst
            ? $"{AsLongAs}{parts.Condition}, {self} {grants}{stop}"
            : $"{self} {grants}{Between}{parts.Condition}.";
        return reading.Rest is { } word ? word + WordDash + line : line;
    }

    // A done record separates its proofs with commas, which a quoted ability holds.
    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", Comma, StringComparison.Ordinal);

    protected override string SelfOf(CardEntity? card) => "This creature";

    /// <summary>The reading of a citation as the card prints it: the card's own line with these parameters, which says how
    /// it names itself.</summary>
    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        var reading = base.UnciteCore(citation.Replace(Comma, ",", StringComparison.Ordinal), card);
        if (reading is null || card is null) return reading;
        return ReadDistinctPrintedLines(card).FirstOrDefault(found => found.Parameters == reading.Parameters);
    }

    /// <summary>The definition of a line with no quote; one with a quote needs the card it is read against
    /// (<see cref="DefineOn"/>).</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) => Defined(reading, null);

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) => Defined(reading, card);

    private static Seq<AbilityDef>? Defined(LineReading reading, CardEntity? card) =>
        Frame(reading, card) is { } frame && Write(frame, card?.Name ?? OwnName) is not null ? Seq.Of<AbilityDef>(frame) : null;

    // The static ability of a reading, or null when its condition or its quote is not one the frame can carry.
    private static AbilityDef? Frame(LineReading reading, CardEntity? card)
    {
        if (Parse(reading.Parameters) is not { } parts || ReadCondition(parts.Condition, card) is not { } condition
            || FilterOf(condition) is not { } when) return null;
        List<AbilityDef> abilities = [.. parts.Keywords.Select(k => new AbilityDef.Keyword(SliceInfo.Sentence(k)))];
        if (parts.Quote is { } quote)
        {
            if (card is null || (parts.Becomes is null ? Quoted(quote, card) : (AbilityDef?)QuotedPump(quote, card)) is not { } given)
                return null;
            abilities.Add(given);
        }
        List<LayerPart> layers = [];
        if (parts.Becomes is { } b)
        {
            // CR 205.1a: every creature type goes and the printed one comes; other types and subtypes stay.
            layers.Add(new LayerPart.Type(TypeChange.Remove(subtypes: CreatureTypes.AllSubtypes)));
            layers.Add(new LayerPart.Type(TypeChange.Add(subtypes: [b.Type])));
            layers.Add(new LayerPart.PtSet(PtFormula.Of(b.Power, b.Toughness)));
        }
        if (parts.Change is { } c) layers.Add(new LayerPart.PtModify(PtFormula.Of(c.Power, c.Toughness)));
        if (abilities.Count > 0) layers.Add(new LayerPart.Abilities(AbilityChange.Add([.. abilities])));
        if (parts.Combat.Length > 0 && CombatRules(parts.Combat) is { } rules)
            return new RuleEffects.StaticCombatRule(Selector.SourceMatching(when), new(rules), new(layers));
        return new AbilityDef.Static(ContinuousEffectDef.Of(Selector.SourceMatching(when), [.. layers]));
    }

    internal static ConditionDef? ReadCondition(string words, CardEntity? card) =>
        ConditionPhrases.Condition(words, card) ?? NamedCounterCondition(words, card);

    private static ConditionDef.SelfHasCounters? NamedCounterCondition(string words, CardEntity? card)
    {
        var verb = words.IndexOf(" has ", StringComparison.Ordinal);
        if (verb <= 0) return null;
        var subject = words[..verb];
        return (subject == "this creature" || SelfReference.IsWholeReference(subject, card))
            ? ConditionPhrases.Condition("it" + words[verb..], card) as ConditionDef.SelfHasCounters : null;
    }

    private static ObjectFilter? FilterOf(ConditionDef condition)
    {
        // These are facts of the ability's own object, asked exactly of it (CR 400.7d, 607.2a); no filter holds them.
        if (condition is ConditionDef.SourceWasKicked or ConditionDef.GiftWasPromised or ConditionDef.HasLinkedExiledCards) return null;
        var filter = condition.AsFilter();
        // Power, toughness and abilities are written no earlier than this effect applies (CR 613.8). A supertype is read
        // through the whole layer pass, so asking it of the object being computed re-enters the pass.
        const CharacteristicSet unread = CharacteristicSet.Power | CharacteristicSet.Toughness | CharacteristicSet.Abilities
            | CharacteristicSet.Supertypes;
        return LiveDefinition.Supports(filter) && (filter.Reads & unread) == 0 ? filter : null;
    }

    private static TriggeredAbilityDef? Quoted(string quote, CardEntity card) =>
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(quote, card, out var session) is { } trigger
        && session.Render(NodeKind.Ability, trigger) == quote
            ? trigger : null;

    // A quoted activation that costs mana alone and pumps a group until end of turn: what the source writer can write.
    private static ActivatedAbilityDef? QuotedPump(string quote, CardEntity card) =>
        Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(quote, card, out var session) is { } activation
        && session.Render(NodeKind.Ability, activation) == quote
        && WritePump(activation, new DefinitionSourceWriter(card.Name)) is not null
            ? activation : null;

    private static string? WritePump(ActivatedAbilityDef activation, DefinitionSourceWriter writer)
    {
        if (activation is not { Costs: [CostDef.Mana mana], Effect: EffectDef.ModifyPt { Who: Affected.Each } pump }
            || pump.SourceIn(writer) is not { } effect
            || activation != new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana(mana.Cost)), default, pump, TimingDef.AnyTime))
            return null;
        return $"new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana({DefinitionLiterals.Literal(mana.Cost)})), default,\n"
            + $"            {effect}, TimingDef.AnyTime)";
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) => Write(ability, cardName);

    // Exactly the effects Frame makes: a source under a condition, a change, then keywords and at most one trigger.
    private static AbilitySourceCall? Write(AbilityDef ability, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        var combat = ability as RuleEffects.StaticCombatRule;
        var (selector, parts) = ability switch
        {
            AbilityDef.Static { CharacteristicDefining: false, FunctionsIn: null, Effect: var effect }
                when effect.Duration == DurationDef.WhileAbilityExists => (effect.Affects, effect.Parts.ToList()),
            RuleEffects.StaticCombatRule rule when WritesCombat(rule) => (rule.Affects, rule.Characteristics.ToList()),
            _ => (null, null),
        };
        if (selector is not SourceSelector { Filter: var when } || when is ObjectFilter.AnyObject || parts is null) return null;

        var filter = when is ObjectFilter.EnteredThisTurn ? writer.Filter(when)
            : ConditionalCombatRestrictionFamily.WriteFilter(when, writer);
        if (filter is null) return null;
        var rest = parts;
        var animates = rest.Any(part => part is LayerPart.Type);
        var lines = new List<string>();
        if (rest is [LayerPart.Type { Change: TypeChange.RemoveTypes { Types.IsEmpty: true, Supertypes.IsEmpty: true } removed },
                LayerPart.Type { Change: TypeChange.AddTypes { Types.IsEmpty: true, Supertypes.IsEmpty: true, Subtypes: [var type] } },
                LayerPart.PtSet { Formula: { Power: Quantity.Constant bp, Toughness: Quantity.Constant bt } }, ..]
            && removed.Subtypes.SequenceEqual(CreatureTypes.AllSubtypes))
        {
            lines.Add("new LayerPart.Type(TypeChange.Remove(subtypes: CreatureTypes.AllSubtypes))");
            lines.Add($"new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.{type}]))");
            lines.Add($"new LayerPart.PtSet(PtFormula.Of({DefinitionLiterals.Number(bp.Value)}, {DefinitionLiterals.Number(bt.Value)}))");
            rest.RemoveRange(0, 3);
        }
        if (rest is [LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } }, ..])
        {
            lines.Add($"new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(p.Value)}, {DefinitionLiterals.Number(t.Value)}))");
            rest.RemoveAt(0);
        }
        if (rest is [LayerPart.Abilities { Change: AbilityChange.AddAbilities add }] && !add.Added.IsDefaultOrEmpty)
        {
            var added = new List<string>();
            for (var i = 0; i < add.Added.Length; i++)
                switch (add.Added[i])
                {
                    case AbilityDef.Keyword { Value: null } k when StaticBonusFamily.IsReadKeyword(SliceInfo.Lower(k.Name)):
                        added.Add($"new AbilityDef.Keyword({DefinitionLiterals.Literal(k.Name)})");
                        break;
                    case TriggeredAbilityDef trigger when i == add.Added.Length - 1
                        && TriggeredLineFamily.SourceOf(trigger, writer) is { } source:
                        added.Add(source);
                        break;
                    case ActivatedAbilityDef activation when i == add.Added.Length - 1
                        && WritePump(activation, writer) is { } pumping:
                        added.Add(pumping);
                        break;
                    default:
                        return null;
                }
            lines.Add($"new LayerPart.Abilities(AbilityChange.Add({string.Join(",\n            ", added)}))");
        }
        else if (rest.Count > 0) return null;
        if (combat is not null)
        {
            var written = string.Join(", ", combat.Changes.Select(CombatSource));
            return AbilitySourceCall.Needing($"WithAbility(new RuleEffects.StaticCombatRule(Selector.SourceMatching({filter}),\n"
                + $"            Seq.Of<RuleChange>({written}), Seq.Of<LayerPart>({string.Join(", ", lines)})))",
                ["Majik.Core.Effects", "Majik.Core.Layers", "Majik.Core.Targeting", .. writer.Namespaces]);
        }
        if (lines.Count == 0) return null;

        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.SourceMatching({filter}),\n            "
            + string.Join(",\n            ", lines) + ")))",
            ["Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Layers", "Majik.Core.Targeting",
                .. animates ? (string[])["Majik.Core.Effects"] : [], .. writer.Namespaces]);
    }
}
