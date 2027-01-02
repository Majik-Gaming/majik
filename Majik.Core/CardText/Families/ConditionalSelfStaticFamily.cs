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
/// can instead set base power and toughness, with or without replacing creature types (CR 205.1a), granting keywords
/// or changing a combat rule. An animation may grant a quoted activation when the reminder confirms the type change.
/// An ability word before the line has no rules meaning (CR 207.2c); it is kept and printed back. A keyword before a dash
/// ("Max speed") does have one, and its line is not read.
/// <para>The condition is one of the printed conditions (<see cref="ConditionDef"/>) as the selector of the source
/// (<see cref="Selector.SourceMatching"/>): the layers ask it as the first part applies (CR 613.6) and the ability stays
/// while it is false (CR 611.3a). Left unread: any other subject, a condition only a live activation can judge, one about
/// power, toughness, or abilities (CR 613.8), one about the ability's own cast or linked cards, and a quote no family
/// reads whole. A later layer can read effective supertypes (CR 205.4, 613.1d). The line must print back exactly.</para>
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

    /// <summary>Fixed base power and toughness, optionally with new creature types or abilities.</summary>
    public const string Animation = "animation";

    private const string Is = "is ";
    private const string BaseSize = "base power and toughness ";
    private const string LosesTypes = " loses all other creature types.)";
    private const string First = "first";
    private const string Last = "last";
    private const string During = "during";
    private const string Always = "always";
    private const string Gets = "gets ";
    private const string Has = "has ";

    [GeneratedRegex(@"^gets (?<power>[+-]\d{1,3})/(?<toughness>[+-]\d{1,3})", RegexOptions.CultureInvariant)]
    private static partial Regex Change();

    [GeneratedRegex(@"^(?:is an? (?<type>[A-Za-z' -]+) with|has) base power and toughness (?<power>\d{1,3})/(?<toughness>\d{1,3})", RegexOptions.CultureInvariant)]
    private static partial Regex Form();

    [GeneratedRegex(@"^(?:(?<type>[A-Za-z' -]+) )?(?<power>\d{1,3})/(?<toughness>\d{1,3})$", RegexOptions.CultureInvariant)]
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

    internal sealed record BaseForm(ImmutableArray<CardSubtype> Types, int Power, int Toughness)
    {
        internal string TypeWords => string.Join(' ', Types.Select(SubtypeNames.Printed));
        internal string SizeWords => FormattableString.Invariant($"{Power}/{Toughness}");
        internal string Citation => Types.IsEmpty ? SizeWords : $"{TypeWords} {SizeWords}";
    }

    /// <summary>What a reading's parameters hold.</summary>
    internal sealed record Parts(StaticClause.Guard Guard, StaticClause.Change? Size, ImmutableArray<string> Keywords,
        string? Quote, BaseForm? Becomes = null, string Combat = "", bool Additional = false, bool RepeatsHas = false)
    {
        internal string Condition => Guard.Words;
        internal (int Power, int Toughness)? Change => Size?.Values;
        internal string? PrintedSize => Size is { } size ? $"{(Additional ? ConditionalSelfStaticFamily.Additional : "")}{size}" : null;
    }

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

    private static readonly string[] OtherPermanentTypes = ["Artifact", "Battle", "Enchantment", "Land", "Planeswalker"];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null) return null;
        if (!StaticClause.MayHaveGuard(text)) return ReadUnguarded(text, card);
        var creature = CanRead(card);
        if (!creature && (!LineText.HasOneFace(card) || card.Faces.Count != 0
            || !OtherPermanentTypes.Any(type => LineText.IsA(card, type)) || !text.Contains(" has \"", StringComparison.Ordinal))) return null;
        var bare = LineText.Bare(text);
        if (!StaticClause.TryStripLabel(bare, out var line, out var word)) return null;
        LineReading? accepted = null;
        foreach (var (guard, body) in StaticClause.SplitGuard(line))
        {
            // The older turn-hexproof partition keeps this exact reading.
            if (guard is { Placement: StaticClause.Placement.During, Words: "during your turn" }
                && body.EndsWith(" has hexproof.", StringComparison.Ordinal)) continue;
            if (Subject(guard, body, card) is not var (self, grants)
                || ReadGrants(guard, grants) is not { } parts
                || !creature && (parts.Quote is null || parts.Size is not null || !parts.Keywords.IsEmpty
                    || parts.Becomes is not null || parts.Combat.Length > 0)
                || parts is { Becomes: not null, Quote: not null }
                    && (guard.Placement != StaticClause.Placement.First || !SaysItLosesOtherTypes(card, bare)))
                continue;
            var condition = ReadCondition(guard.Words, card) ?? (parts.Combat.Length > 0 ? StaticClause.ReadDeclarationCounters(guard.Words, card) : null);
            if (self is "it" or "it's" && condition?.AsksTheSource != true && !IsRuleOnly(parts)
                || guard.Placement != StaticClause.Placement.During && guard.Words.StartsWith("during ", StringComparison.Ordinal)) continue;
            var reading = Reading(parts, self) with { Rest = word };
            if (Print(parts, self, word) != bare || Frame(parts, card, condition) is null) continue;
            if (accepted is not null) return null;
            accepted = reading;
        }
        return accepted;
    }

    private static (string Subject, string Parts)? Subject(StaticClause.Guard guard, string body, CardEntity card) =>
        guard.Placement == StaticClause.Placement.First && body.StartsWith("it's ", StringComparison.Ordinal)
            ? ("it's", Is + body[5..])
            : StaticClause.Subject(body, card, pronoun: guard.Placement == StaticClause.Placement.First);

    private LineReading? ReadUnguarded(string text, CardEntity card)
    {
        if (!text.EndsWith('.') || !text.Contains(" gets ", StringComparison.Ordinal)
            && !text.Contains(" has ", StringComparison.Ordinal) || !CanRead(card)) return null;
        var bare = LineText.Bare(text);
        if (StaticClause.Subject(bare, card, pronoun: false) is not var (self, body)
            || Grants(body) is not (var size, var keywords, null, null)
            || keywords.Any(word => !StaticBonusFamily.IsReadKeyword(word))) return null;
        var parts = new Parts(new(StaticClause.Placement.None, ""), size, keywords, null);
        return Print(parts, self, null) == bare ? Reading(parts, self) : null;
    }

    private static bool SaysItLosesOtherTypes(CardEntity card, string bare) =>
        card.OracleText?.Split('\n').Any(paragraph => LineText.Bare(paragraph) == bare
            && paragraph.TrimEnd().EndsWith(LosesTypes, StringComparison.Ordinal)) == true;

    // "gets +N/+M.", "gets +N/+M and has …", "has …" or "is a … with base power and toughness N/M, …"; a list that ends
    // in a quote has no period of its own.
    private static (StaticClause.Change? Size, ImmutableArray<string> Keywords, string? Quote,
        BaseForm? Becomes)? Grants(string grants)
    {
        StaticClause.Change? change = null;
        BaseForm? becomes = null;
        var list = grants;
        if (grants.StartsWith(Is, StringComparison.Ordinal))
        {
            // The animation gives a quoted activated ability, after the keywords if any.
            if (Form().Match(grants) is not { Success: true } form || ReadBaseForm(form) is not { Types.Length: 1 } quotedForm)
                return null;
            becomes = quotedForm;
            list = grants[form.Length..];
            var and = list.StartsWith(", ", StringComparison.Ordinal) ? ", " : " and ";
            if (!list.StartsWith(and, StringComparison.Ordinal)) return null;
            list = Has + list[and.Length..];
        }
        else if (grants.StartsWith(Gets, StringComparison.Ordinal))
        {
            var found = Change().Match(grants);
            if (StaticClause.ReadChange(found) is not { } pt) return null;
            change = pt;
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

        if (quote is null)
            return becomes is null && StaticBonusFamily.KeywordsOf(list, StaticBonusFamily.IsAttachedKeyword) is { } items
                ? (change, items, null, null) : null;
        var words = list.Split([", and ", " and ", ", ", " and", ","], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Any(w => !StaticBonusFamily.IsReadKeyword(w)) || words.Distinct(StringComparer.Ordinal).Count() != words.Length) return null;
        return (change, [.. words], quote, becomes);
    }

    private static BaseForm? ReadBaseForm(Match form)
    {
        if (StaticClause.ReadCreatureSubtypes(form.Groups["type"].Value) is not { } types) return null;
        return new([.. types], int.Parse(form.Groups["power"].Value, CultureInfo.InvariantCulture),
            int.Parse(form.Groups["toughness"].Value, CultureInfo.InvariantCulture));
    }

    private LineReading Reading(Parts parts, string self) => new(Name, string.Join(';',
        parts.Guard.Placement switch
        {
            StaticClause.Placement.First => First, StaticClause.Placement.Last => Last,
            StaticClause.Placement.During => During, _ => Always,
        },
        parts.Becomes?.Citation ?? parts.PrintedSize ?? "",
        (parts.RepeatsHas ? "has:" : "") + string.Join('|', parts.Keywords) + (parts.Combat.Length == 0 ? "" : "#" + parts.Combat),
        parts.Condition,
        parts.Quote ?? ""), Self: self);

    /// <summary>What a citation's parameters hold, or null when they are not ones this family writes.</summary>
    internal static Parts? Parse(string parameters)
    {
        var terms = parameters.Split(';', 5);
        if (terms is not [var order, var change, var keywords, var condition, var quote] || order is not (First or Last or During or Always)
            || (order == Always) != (condition.Length == 0)) return null;
        var hash = keywords.IndexOf('#');
        var combat = hash < 0 ? "" : keywords[(hash + 1)..];
        if (hash >= 0 && (quote.Length > 0 || CombatRules(combat) is null) || order == Always && (hash >= 0 || quote.Length > 0)) return null;
        if (hash >= 0) keywords = keywords[..hash];
        var repeatsHas = keywords.StartsWith("has:", StringComparison.Ordinal);
        if (repeatsHas) keywords = keywords["has:".Length..];
        var additional = change.StartsWith(Additional, StringComparison.Ordinal);
        if (additional) change = change[Additional.Length..];
        StaticClause.Change? pt = null;
        BaseForm? becomes = null;
        if (CitedForm().Match(change) is { Success: true } form)
        {
            becomes = ReadBaseForm(form);
            if (becomes is null || order == Always || additional
                || quote.Length > 0 && (order != First || becomes.Types.Length != 1)) return null;
        }
        else if (change.Length > 0)
        {
            var match = Change().Match(Gets + change);
            if (match.Length != Gets.Length + change.Length || StaticClause.ReadChange(match) is not { } signed) return null;
            pt = signed;
        }
        var words = StaticClause.Keywords(keywords);
        if (words.Any(w => quote.Length > 0 || order == Always
                ? !StaticBonusFamily.IsReadKeyword(w) : !StaticBonusFamily.IsAttachedKeyword(w))
            || words.Distinct(StringComparer.Ordinal).Count() != words.Length
            || repeatsHas && (becomes is not { Types.IsEmpty: true } || words.IsEmpty || quote.Length > 0)
            || becomes is null && pt is null && words.IsEmpty && quote.Length == 0 && combat.Length == 0) return null;
        var placement = order switch
        {
            First => StaticClause.Placement.First, Last => StaticClause.Placement.Last,
            During => StaticClause.Placement.During, _ => StaticClause.Placement.None,
        };
        return new(new(placement, condition), pt, words, quote.Length == 0 ? null : quote, becomes, combat, additional, repeatsHas);
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Self is { Length: > 0 } self && Parse(reading.Parameters) is { } parts
            ? Print(parts, self, reading.Rest) : null;

    private static string Print(Parts parts, string self, string? label)
    {
        if (parts.Becomes is { } b)
        {
            var prefix = $"{self} has ";
            if (!b.Types.IsEmpty)
            {
                var types = b.TypeWords;
                var article = "AEIOU".Contains(types[0]) ? "an" : "a";
                prefix = $"{(self == "it's" ? self : self + " is")} {article} {types} with ";
            }
            var size = BaseSize + b.SizeWords;
            var items = parts.Keywords.Insert(0, size);
            if (parts.Quote is not null) items = items.Add($"\"{parts.Quote}\"");
            var body = parts.RepeatsHas ? $"{size} and has {StaticBonusFamily.List(parts.Keywords)}" : StaticBonusFamily.List(items);
            return StaticClause.WithLabel(parts.Guard.Print(prefix + body + parts.Combat, parts.Quote is null ? "." : ""), label);
        }
        // "gets +2/+2, has flying, and attacks each combat if able": the combat rule is the last item of the list.
        var grants = parts.Size is not null && !parts.Keywords.IsEmpty && parts.Combat.StartsWith(", and ", StringComparison.Ordinal)
            ? $"{Gets}{parts.PrintedSize}, {StaticClause.PrintBonus(null, parts.Keywords)}"
            : StaticClause.PrintBonus(parts.PrintedSize, parts.Keywords, parts.Quote);
        return StaticClause.WithLabel(parts.Guard.Print($"{self} {grants}{parts.Combat}", parts.Quote is null ? "." : ""), label);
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
        if (Parse(reading.Parameters) is not { } parts) return null;
        if (parts.Guard.Placement == StaticClause.Placement.None) return Frame(parts, card, null);
        return Frame(parts, card, ReadCondition(parts.Condition, card)
                ?? (parts.Combat.Length > 0 ? StaticClause.ReadDeclarationCounters(parts.Condition, card) : null));
    }

    private static bool IsRuleOnly(Parts parts) =>
        parts.Combat.Length > 0 && parts.Size is null && parts.Keywords.IsEmpty && parts.Becomes is null && parts.Quote is null;

    private static AbilityDef? Frame(Parts parts, CardEntity? card, ConditionDef? condition)
    {
        var filter = parts.Guard.Placement switch
        {
            StaticClause.Placement.None => ObjectFilter.Any,
            _ when IsRuleOnly(parts) => StaticClause.ReadDeclarationCondition(parts.Condition, card),
            _ => condition is null ? null : FilterOf(condition, animates: parts.Becomes is { Types.IsEmpty: false }),
        };
        if (filter is not { } when) return null;
        List<AbilityDef> abilities = [.. parts.Keywords.Select(SliceInfo.Sentence).SelectMany(StaticBonusFamily.Given)];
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
            if (!b.Types.IsEmpty)
            {
                layers.Add(new LayerPart.Type(TypeChange.Remove(subtypes: CreatureTypes.AllSubtypes)));
                layers.Add(new LayerPart.Type(TypeChange.Add(subtypes: b.Types)));
            }
            layers.Add(new LayerPart.PtSet(PtFormula.Of(b.Power, b.Toughness)));
        }
        if (parts.Size is { } c) layers.Add(c.LayerPart());
        if (abilities.Count > 0) layers.Add(new LayerPart.Abilities(AbilityChange.Add([.. abilities])));
        var affects = StaticClause.Affects(Selector.Source, when);
        if (parts.Combat.Length > 0 && CombatRules(parts.Combat) is { } rules)
            return new RuleEffects.StaticCombatRule(affects, new(rules), new(layers));
        return new AbilityDef.Static(ContinuousEffectDef.Of(affects, [.. layers]));
    }

    internal static ConditionDef? ReadCondition(string words, CardEntity? card) =>
        words switch
        {
            "you control a transformed permanent" => new ConditionDef.YouControl(new ObjectFilter.IsTransformed()),
            "this creature is enchanted by exactly one Aura" => new ConditionDef.HasAttached(CardSubtype.Aura) { AtMost = 1 },
            "this creature is enchanted by exactly two Auras" => new ConditionDef.HasAttached(CardSubtype.Aura) { AtLeast = 2, AtMost = 2 },
            "this creature is enchanted by three or more Auras" => new ConditionDef.HasAttached(CardSubtype.Aura) { AtLeast = 3 },
            _ => StaticClause.ReadModifiedSource(words, card) ?? StaticClause.ReadCondition(words, card),
        };

    private static ObjectFilter? FilterOf(ConditionDef condition, bool animates)
    {
        // These are facts of the ability's own object, asked exactly of it (CR 400.7d, 607.2a); no filter holds them.
        if (condition is ConditionDef.SourceWasKicked or ConditionDef.GiftWasPromised or ConditionDef.HasLinkedExiledCards) return null;
        var filter = condition.AsFilter();
        // CR 205.4, 613.1d, 613.8. Later layers read the effective supertypes. An animation
        // starts in layer 4, before its type line is settled, so its condition excludes supertype reads.
        var unread = CharacteristicSet.Power | CharacteristicSet.Toughness | CharacteristicSet.Abilities;
        if (animates) unread |= CharacteristicSet.Supertypes;
        return LiveDefinition.SupportsStatic(filter) && (filter.Reads & unread) == 0 ? filter : null;
    }

    private static TriggeredAbilityDef? Quoted(string quote, CardEntity card) =>
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(quote, card, out var session) is { } trigger
        && session.Render(NodeKind.Ability, trigger) == quote ? trigger : QuotedAbility.ReadLiveTrigger(quote, card);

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
    internal static AbilitySourceCall? Write(AbilityDef ability, string cardName)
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
        if (selector is not SourceSelector { Filter: var when } || parts is null) return null;

        var sourceSelector = "Selector.Source";
        if (when is not ObjectFilter.AnyObject)
        {
            var filter = ConditionalCombatRestrictionFamily.WriteFilter(when, writer) ?? writer.Filter(when);
            if (filter is null) return null;
            sourceSelector = $"Selector.SourceMatching({filter})";
        }
        var rest = parts;
        var animates = rest.Any(part => part is LayerPart.Type);
        var lines = new List<string>();
        if (rest is [LayerPart.Type { Change: TypeChange.RemoveTypes { Types.IsEmpty: true, Supertypes.IsEmpty: true } removed },
                LayerPart.Type { Change: TypeChange.AddTypes { Types.IsEmpty: true, Supertypes.IsEmpty: true, Subtypes: var types } },
                LayerPart.PtSet, ..]
            && removed.Subtypes.SequenceEqual(CreatureTypes.AllSubtypes)
            && !types.IsEmpty && types.All(CreatureTypes.IsCreatureType))
        {
            lines.Add("new LayerPart.Type(TypeChange.Remove(subtypes: CreatureTypes.AllSubtypes))");
            lines.Add($"new LayerPart.Type(TypeChange.Add(subtypes: [{string.Join(", ", types.Select(type => $"CardSubtype.{type}"))}]))");
            rest.RemoveRange(0, 2);
        }
        if (rest is [LayerPart.PtSet { Formula: { Power: Quantity.Constant bp, Toughness: Quantity.Constant bt } }, ..])
        {
            lines.Add($"new LayerPart.PtSet(PtFormula.Of({DefinitionLiterals.Number(bp.Value)}, {DefinitionLiterals.Number(bt.Value)}))");
            rest.RemoveAt(0);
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
                    case AbilityDef.Keyword or ProtectionGrantDef when StaticBonusFamily.GivenSource(add.Added[i]) is { } keyword:
                        added.Add(keyword);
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
            var rules = combat.Changes.Select(rule => StaticClause.CombatSource(rule, writer)).ToArray();
            if (rules.Any(rule => rule is null)) return null;
            var written = string.Join(", ", rules);
            return AbilitySourceCall.Needing($"WithAbility(new RuleEffects.StaticCombatRule({sourceSelector},\n"
                + $"            Seq.Of<RuleChange>({written}), Seq.Of<LayerPart>({string.Join(", ", lines)})))",
                ["Majik.Core.Effects", "Majik.Core.Layers", "Majik.Core.Targeting", .. writer.Namespaces]);
        }
        if (lines.Count == 0) return null;

        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of({sourceSelector},\n            "
            + string.Join(",\n            ", lines) + ")))",
            ["Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Layers", "Majik.Core.Targeting",
                .. animates ? (string[])["Majik.Core.Effects"] : [], .. writer.Namespaces]);
    }
}
