using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A static bonus with a live count (CR 611.3a, 613.4c), for the creature an Equipment or an Aura is attached to
/// (CR 301.5, 303.4) or for a group the shared group reader prints back exactly: "[subject] gets +N/+M for each [noun]."
/// and "[subject] gets +X/+0, where X is [value]." ("get" for a group), also with keywords ("and has",
/// CR 613.1f), and the ability word "Domain". The noun is <see cref="CountNoun"/>'s; the count is of the source's
/// controller's "you" (CR 109.5) and is read in the view on every pass, never fixed.
/// <para>Left unread: a count of counters on the source, players or this turn's events, or of a noun <see cref="CountNoun"/>
/// does not read; "attached to it", "its" and "it" (a count of the affected creature, not of the source); "other" unless
/// it leaves out the source alone (an Aura counting other enchantments, an Equipment other artifacts); a sum of two
/// counts; a condition; a quoted ability; a card that is also a creature.</para>
/// <para>Parameters: "Domain " when the ability word is printed, the subject, the change, the keywords joined by "|",
/// then "; " and the noun's words: <c>equipped +1/+1; artifact you control</c>,
/// <c>of:creatures_you_control +0/+1 vigilance; Gate you control</c>. A change that holds X is the "where X is" form.</para>
/// </summary>
public sealed partial class StaticCountBonusFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-count-bonus";
    private const string Project = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352461197";
    private const string Domain = "Domain ";
    private const string DomainLabel = "Domain — ";
    private const string Equipped = "equipped";
    private const string Enchanted = "enchanted";
    private const string Group = "of:";
    private const string ForEach = " for each ";
    internal const string WhereX = ", where X is ";
    private const string NumberOf = "the number of ";

    [GeneratedRegex(@"^(?<domain>Domain — )?(?<subject>[^.,""]+?) (?<verb>gets|get) (?<power>[+-](?:\d|X))/(?<toughness>[+-](?:\d|X))(?:(?: for each (?<each>[^.""]+?))?(?: and (?:has|have) (?<keywords>[a-z ,]+))?|, where X is (?<where>[^.""]+?))\.$")]
    private static partial Regex Line();

    [GeneratedRegex(@"^(?<domain>Domain )?(?<subject>equipped|enchanted|of:[A-Za-z0-9_'+/\-]+) (?<power>[+-](?:\d|X))/(?<toughness>[+-](?:\d|X))(?: (?<keywords>[a-z ]+(?:\|[a-z ]+)*))?; (?<noun>[^.;""]+)$")]
    private static partial Regex Cited();

    internal readonly record struct Term(char Sign, int? Number)
    {
        /// <summary>The printed value: a number, or X.</summary>
        public string Printed => $"{Sign}{(Number is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "X")}";
    }

    private sealed record Parts(bool IsDomain, string Subject, Term Power, Term Toughness,
        ImmutableArray<string> Keywords, string Noun, Quantity Value, ZoneSelector? Members)
    {
        internal bool IsWhere => Power.Number is null || Toughness.Number is null;
    }

    public StaticCountBonusFamily()
        : base(FamilyName, "CR 109.5", "CR 301.5", "CR 303.4", "CR 611.3a", "CR 613.1f", "CR 613.4c") =>
        Info = Info with { Item = Project };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        // The words every line of this family holds, asked of the printed line before anything is built from it.
        if (!text.Contains(ForEach, StringComparison.Ordinal) && !text.Contains(WhereX, StringComparison.Ordinal)) return null;
        if (card is not { Layout: null or "normal", Faces.Count: 0 } || printed.Face is not null || !LineText.HasOneFace(card)
            || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var line = LineText.Bare(text).Replace('−', '-');
        if (Line().Match(line) is not { Success: true } m || !m.Groups["each"].Success && !m.Groups["where"].Success)
            return null;

        var source = NamedQualityWords.SourceFor(line, card);
        var subject = m.Groups["subject"].Value;
        string cited;
        if (m.Groups["verb"].Value == "gets")
        {
            var equipment = subject == "Equipped creature";
            if (!equipment && subject != "Enchanted creature" || LineText.IsA(card, "Creature")
                || !card.TypeLine.Contains(equipment ? "Equipment" : "Aura", StringComparison.Ordinal)) return null;
            cited = equipment ? Equipped : Enchanted;
        }
        else
        {
            var all = subject.StartsWith("All ", StringComparison.Ordinal);
            if (AffectedGroupFamily.ReadDeclarationGroup(all ? subject[4..] : subject) is not { } group
                || AffectedGroupFamily.PrintDeclarationGroup(group.Filter) is not { } phrase) return null;
            cited = Group + (all ? "all_" : "") + phrase.Replace(' ', '_');
        }

        var keywords = "";
        if (m.Groups["keywords"].Success)
        {
            if (StaticBonusFamily.KeywordsOf(m.Groups["keywords"].Value) is not { } read) return null;
            keywords = " " + string.Join('|', read);
        }
        var noun = m.Groups["each"].Success ? m.Groups["each"].Value : CiteWhere(m.Groups["where"].Value);
        var reading = new LineReading(Name,
            $"{(m.Groups["domain"].Success ? Domain : "")}{cited} {m.Groups["power"].Value}/{m.Groups["toughness"].Value}{keywords}; {noun}")
        {
            NamedSource = source,
        };
        return PrintLine(reading) == line ? reading : null;
    }

    private static Parts? Parse(LineReading reading)
    {
        var parameters = reading.Parameters;
        var card = reading.NamedSource;
        if (Cited().Match(parameters) is not { Success: true } m) return null;
        if (TermOf(m.Groups["power"].Value) is not { } power || TermOf(m.Groups["toughness"].Value) is not { } toughness)
            return null;
        var isWhere = power.Number is null || toughness.Number is null;
        var noun = m.Groups["noun"].Value;
        // "Artifact and/or enchantment" counts a permanent that is both once, as "artifact or enchantment" does.
        var value = isWhere ? WhereValue(noun, card)
            : CountNoun.Read(noun, plural: false, andOr: noun.Contains(" and/or ", StringComparison.Ordinal), card: card);
        if (value is null) return null;
        // "+0/+0 for each" changes nothing.
        if (!isWhere && power.Number == 0 && toughness.Number == 0) return null;

        ImmutableArray<string> keywords = [];
        if (m.Groups["keywords"].Success)
        {
            var items = m.Groups["keywords"].Value.Split('|');
            if (isWhere || items.Any(item => !StaticBonusFamily.IsReadKeyword(item))
                || items.Distinct(StringComparer.Ordinal).Count() != items.Length) return null;
            keywords = [.. items];
        }

        var subject = m.Groups["subject"].Value;
        ZoneSelector? members = null;
        if (subject.StartsWith(Group, StringComparison.Ordinal))
        {
            var phrase = subject[Group.Length..].Replace('_', ' ');
            if (phrase.StartsWith("all ", StringComparison.Ordinal)) phrase = phrase[4..];
            if (AffectedGroupFamily.ReadDeclarationGroup(phrase) is not { } group
                || AffectedGroupFamily.PrintDeclarationGroup(group.Filter) != phrase
                || !StaticBonusFamily.GroupTerms.Reads(group.Filter, !keywords.IsEmpty)
                || TargetSpecSource.WriteFilter(group.Filter) is null) return null;
            members = group;
        }
        return Counts(value, subject)
            ? new Parts(m.Groups["domain"].Success, subject, power, toughness, keywords, noun, value, members)
            : null;
    }

    internal static string CiteWhere(string words) => words.StartsWith(NumberOf, StringComparison.Ordinal)
        ? words[NumberOf.Length..] : words;

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    internal static string WhereWords(string cite) => cite.StartsWith("the ", StringComparison.Ordinal) || cite == "your life total"
        ? cite : NumberOf + cite;

    internal static Quantity? WhereValue(string cite, CardEntity? card = null) => CountNoun.LiveValue(WhereWords(cite), card) is { } value
        ? value == Quantity.YourLife ? Quantity.Nonnegative(value) : value
        : null;

    internal static Term? TermOf(string printed) =>
        printed[1..] == "X" ? new Term(printed[0], null)
        : int.TryParse(printed.AsSpan(1), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var n) ? new Term(printed[0], n) : null;

    // Whether the count is the source's: "attached to it" is the affected creature's, and "other" leaves out the creature
    // or the member, which the count cannot say; only a count no affected creature can be in by that type says the source.
    private static bool Counts(Quantity value, string subject)
    {
        var selector = value switch
        {
            Quantity.CountOf { Selector: ZoneSelector zone } => zone,
            Quantity.GreatestManaValueOf { Selector: ZoneSelector zone } => zone,
            Quantity.TotalManaValueOf { Selector: ZoneSelector zone } => zone,
            Quantity.DistinctOf { Selector: ZoneSelector zone } => zone,
            _ => null,
        };
        if (selector is null) return true;
        var filter = selector.Filter;
        if (StaticBonusFamily.GroupTerms.Has(filter, ObjectFilter.AttachedToSource)) return false;
        if (!StaticBonusFamily.GroupTerms.Has(filter, ObjectFilter.Other)) return true;
        var own = subject switch
        {
            Enchanted => CardType.Enchantment,
            Equipped => CardType.Artifact,
            _ => (CardType?)null,
        };
        return own is { } type && StaticBonusFamily.GroupTerms.Has(filter, ObjectFilter.Is(type))
            && !StaticBonusFamily.GroupTerms.Has(filter, ObjectFilter.Is(CardType.Creature));
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Self is not null || reading.Rest is not null || Parse(reading) is not { } parts) return null;
        var group = parts.Members is not null;
        var subject = parts.Subject switch
        {
            Equipped => "Equipped creature",
            Enchanted => "Enchanted creature",
            _ => SliceInfo.Sentence(parts.Subject[Group.Length..].Replace('_', ' ')),
        };
        var keywords = parts.Keywords.IsEmpty ? "" : $" and {(group ? "have" : "has")} {StaticBonusFamily.List(parts.Keywords)}";
        var count = parts.IsWhere ? WhereX + WhereWords(parts.Noun) : ForEach + parts.Noun;
        return $"{(parts.IsDomain ? DomainLabel : "")}{subject} {(group ? "get" : "gets")} "
            + $"{parts.Power.Printed}/{parts.Toughness.Printed}{count}{keywords}.";
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && TryRender(reading) is not null && Parse(reading) is { } parts
            ? Seq.Of<AbilityDef>(new AbilityDef.Static(Effect(parts))) : null;

    private static ContinuousEffectDef Effect(Parts parts)
    {
        List<LayerPart> layers =
            [new LayerPart.PtModify(new PtFormula(Of(parts.Power, parts.Value, parts.IsWhere), Of(parts.Toughness, parts.Value, parts.IsWhere)))];
        if (!parts.Keywords.IsEmpty)
            layers.Add(new LayerPart.Abilities(AbilityChange.AddKeywords([.. parts.Keywords.Select(SliceInfo.Sentence)])));
        return ContinuousEffectDef.Of(parts.Members ?? Selector.AttachedTo, [.. layers]);
    }

    internal static Quantity? Of(Term term, Quantity amount, bool isWhere)
    {
        var sign = term.Sign == '-' ? -1 : 1;
        if (term.Number is { } each)
        {
            if (each == 0) return null;
            // The "+1" beside an X is a number of its own, not times the count.
            if (isWhere) return Quantity.Of(sign * each);
            return each * sign == 1 ? amount : amount * (each * sign);
        }
        return sign == 1 ? amount : amount * -1;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not AbilityDef.Static { CharacteristicDefining: false, FunctionsIn: null } made
            || made.Effect.Parts is not [LayerPart.PtModify { Delta: var delta }, ..] || made.Effect.Parts.Length > 2)
            return null;
        ImmutableArray<string> keywords = [];
        if (made.Effect.Parts.Length == 2)
        {
            if (made.Effect.Parts[1] is not LayerPart.Abilities { Change: AbilityChange.AddAbilities add }
                || add.Added.Any(a => a is not AbilityDef.Keyword { Value: null } k || !k.Equals(new AbilityDef.Keyword(k.Name))
                    || !StaticBonusFamily.IsReadKeyword(SliceInfo.Lower(k.Name)))) return null;
            keywords = [.. add.Added.Select(a => ((AbilityDef.Keyword)a).Name)];
        }
        if (CountOf(delta.Power) is null && CountOf(delta.Toughness) is null) return null;

        var writer = new DefinitionSourceWriter(cardName);
        string selector;
        if (made.Effect.Affects == Selector.AttachedTo) selector = "Selector.AttachedTo";
        else if (made.Effect.Affects is ZoneSelector { Zone: ZoneType.Battlefield } members
            && AffectedGroupFamily.PrintDeclarationGroup(members.Filter) is { } phrase
            && AffectedGroupFamily.ReadDeclarationGroup(phrase) == members
            && StaticBonusFamily.GroupTerms.Reads(members.Filter, !keywords.IsEmpty)
            && TargetSpecSource.WriteFilter(members.Filter) is { } filter)
        {
            selector = $"Selector.Permanents({filter})";
            writer.Namespaces.Add("Majik.Core.Cards.Types");
            foreach (var needed in TargetSpecSource.NamespacesOf(filter)) writer.Namespaces.Add(needed);
        }
        else return null;
        if (made.Effect.Duration != DurationDef.WhileAbilityExists) return null;

        if (Written(delta.Power, writer) is not { } power || Written(delta.Toughness, writer) is not { } toughness) return null;
        var granted = keywords.IsEmpty ? ""
            : $",\n            new LayerPart.Abilities(AbilityChange.AddKeywords({string.Join(", ", keywords.Select(DefinitionLiterals.Literal))}))";
        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of({selector},\n"
            + $"            new LayerPart.PtModify(new PtFormula({power},\n                {toughness})){granted})))",
            [.. writer.Namespaces, "Majik.Core.Layers", "Majik.Core.Targeting"]);
    }

    private static Quantity? CountOf(Quantity? quantity) => quantity switch
    {
        Quantity.Product(var value, _) => CountOf(value),
        Quantity.CountOf or Quantity.CardTypesOf or Quantity.BasicLandTypesOf or Quantity.DistinctOf
            or Quantity.GreatestManaValueOf or Quantity.TotalManaValueOf or Quantity.AtLeastZero or Quantity.PartyOfYou => quantity,
        _ => null,
    };

    private static string? Written(Quantity? quantity, DefinitionSourceWriter writer) => quantity switch
    {
        null => "null",
        Quantity.Product(var value, var times) when CountOf(value) == value =>
            QuantitySource.Write(value, writer) is { } factor ? $"{factor} * {DefinitionLiterals.Number(times)}" : null,
        Quantity.Constant => QuantitySource.Write(quantity, writer),
        _ when CountOf(quantity) == quantity => QuantitySource.Write(quantity, writer),
        _ => null,
    };
}
