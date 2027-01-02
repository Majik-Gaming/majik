using System.Collections.Frozen;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A group of permanents an effect acts on, picked as it resolves and no others (CR 611.2c): "creatures you control",
/// "other creatures you control", "each blocked creature", "creature tokens you control", "all creatures", the plural of a
/// creature type ("Goblins and Orcs you control"), two groups together ("red creatures and white creatures you control",
/// "each equipped creature and Equipment you control"), and a card with its namesakes ("this creature and each other creature
/// with the same name as it", CR 201.2a). "Enchanted creature and other creatures that share a creature type with it" is an
/// Aura's own group (CR 303.4, 205.3m).
/// <para>One group is an optional "each" or "all", an optional "other", at most one word before the noun (a colour, "artifact",
/// "snow", "legendary", "historic", "attacking", "blocking", "blocked", "equipped", "enchanted" or a size, "1/1"), the noun ("creature",
/// "permanent", "creature token", a type and "creature", or a creature type or two; plural without "each"), an optional "you
/// control" and an optional qualifier: "with" a keyword, keywords joined by "and/or", counters or a power; "named" the card's
/// own name; "that's a [type] or a [type]" (CR 205.3m). Two groups share one "you control". "Each" makes the subject singular,
/// "gets"; every other group is plural, "get". A plural of a creature type with no "you control" takes "all".</para>
/// <para>The words become the terms of an <see cref="ObjectFilter"/> and are written back from those terms: a term the reader
/// drops or widens is a word the line printed and the rendering has not.</para>
/// </summary>
public sealed partial class AffectedGroupFamily : INodeFamily<Affected.Each>
{
    private static readonly string[] Colors = ["white", "blue", "black", "red", "green"];

    private const string AuraGroup = "enchanted creature and other creatures that share a creature type with it";

    private static readonly ObjectFilter AuraCreatures = ObjectFilter.AttachedHost
        | (ObjectFilter.Is(CardType.Creature) & ObjectFilter.SharesCreatureTypeWithAttachedHost);

    internal static bool IsAuraGroup(Affected? who) =>
        who is Affected.Each { Filter: ZoneSelector { Filter: var filter } } && filter == AuraCreatures;

    private const string AndNamesakes = " and each other creature with the same name as it";

    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);

    /// <summary>The source itself, and every other creature that has a name in common with it.</summary>
    private static readonly ObjectFilter SourceAndNamesakes =
        !ObjectFilter.Other | (Creature & ObjectFilter.Other & ObjectFilter.SharesNameWithSource);

    private static readonly ObjectFilter Equipped = StaticClause.StatusFilter("equipped")!;

    private static readonly ObjectFilter Enchanted = ObjectFilter.Enchanted;
    private const string EnchantedQualifier = "that are enchanted";

    private static readonly System.Text.RegularExpressions.Regex Size = new(@"^(\d+)/(\d+)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly System.Text.RegularExpressions.Regex ThatIs = new(@"^that's (an?) (\w+) or (an?) (\w+)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Permanent subtypes by their plural (CR 205.3).</summary>
    private static readonly System.Collections.Frozen.FrozenDictionary<string, CardSubtype> Plurals = Enum.GetValues<CardSubtype>()
        .Where(SubtypeClasses.IsPermanentSubtype)
        .GroupBy(Plural, StringComparer.Ordinal).Where(g => g.Count() == 1)
        .ToDictionary(g => g.Key, g => g.Single(), StringComparer.Ordinal)
        .ToFrozenDictionary(StringComparer.Ordinal);

    internal static CardSubtype? SubtypeByPlural(string word) => Plurals.TryGetValue(word, out var type) ? type : null;

    internal static string Plural(CardSubtype type)
    {
        var name = type.ToString();
        return name switch
        {
            "Aetherborn" or "Eldrazi" or "Equipment" or "Merfolk" or "Plains" or "Spacecraft" or "Spawn" or "Treefolk" => name,
            "Hero" => "Heroes", "Mouse" => "Mice", "Octopus" => "Octopuses", "Pegasus" => "Pegasi",
            "Elf" => "Elves", "Wolf" => "Wolves", "Werewolf" => "Werewolves", "Dwarf" => "Dwarves", "Fungus" => "Fungi",
            _ when name.EndsWith('y') && !"aeiou".Contains(name[^2]) => name[..^1] + "ies",
            _ when name.EndsWith('x') || name.EndsWith("sh", StringComparison.Ordinal) || name.EndsWith("ch", StringComparison.Ordinal) => name + "es",
            _ => name + "s",
        };
    }

    public string Id => "affected.group";

    public NodeKind Kind => NodeKind.Filter;

    public Type NodeType => typeof(Affected.Each);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 611.2c", "CR 109.5", "CR 201.2a", "CR 205.3m", "CR 111.1", "CR 301.5", "CR 303.4", "CR 509.1h"],
        Item = SliceInfo.Item,
        Form = ProofForm.Scenarios,
        Exclusions = [new ScenarioExclusion(Scenario.Replacement, "CR 611.1, 614.1: what an effect affects is a description of objects, not an event; no replacement effect applies to it")],
    };

    public Affected.Each? Read(Phrase phrase, IGrammar grammar)
    {
        if (string.Equals(phrase.Text, AuraGroup, StringComparison.OrdinalIgnoreCase))
            return phrase.Card?.TypeLine.Contains(nameof(CardSubtype.Aura), StringComparison.Ordinal) == true
                ? new Affected.Each(Selector.Permanents(AuraCreatures))
                : null;

        if (phrase.Text.EndsWith(AndNamesakes, StringComparison.Ordinal))
        {
            var self = phrase.Text[..^AndNamesakes.Length];
            return SelfReference.IsWholeReference(self, phrase.Card)
                ? new Affected.Each(Selector.Permanents(SourceAndNamesakes), sourceReference: self)
                : null;
        }

        var words = phrase.Text.Split(' ');
        words[0] = IsTypeWord(words[0]) ? words[0] : SliceInfo.Lower(words[0]);
        var each = words[0] == "each";
        if (each) words = words[1..];
        if (words.Length == 0) return null;
        var filter = Group(words, each, phrase, grammar) ?? Joined(words, each);
        return filter is null ? null : new Affected.Each(Selector.Permanents(filter), distributive: each);
    }

    /// <summary>One group, with its "other", controller and qualifier.</summary>
    private static ObjectFilter? Group(string[] words, bool each, Phrase phrase, IGrammar grammar,
        bool declaration = false, bool sweep = false, bool withoutKeyword = false)
    {
        var i = 0;
        var all = !each && words[i] == "all" && words.Length > 1;
        if (all) i++;
        var other = i < words.Length && words[i] == "other";
        if (other) i++;
        if (Member(words, ref i, each, sweep, declaration, EntryHistoryPhrase.HasRelativeClause(phrase.Text)) is not { } member)
            return null;

        var tail = string.Join(" ", words, i, words.Length - i);
        var controller = ControllerPhrase.ReadGroupRider(ref tail, anyController: declaration);
        ObjectFilter? qualifier = null;
        ObjectFilter? trailingController = null;
        if (tail.Length > 0)
        {
            if (NamedQualifier(tail) is not null && controller is null)
                trailingController = ReadNamedController(ref tail);
            qualifier = withoutKeyword && tail.StartsWith("without ", StringComparison.Ordinal)
                ? SweepQualifier(tail, each, phrase)
                : Qualifier(tail, member, each, phrase, grammar, declaration);
            if (qualifier is null) return null;
        }

        // Without "each": "creatures" alone says no group ("all creatures" does), and neither does "permanents" alone; a plural of
        // a type is a group of every such permanent only when it is "all" of them.
        var bare = controller is null && !other && member.Modifier is null && !member.Token;
        if (!each && !declaration)
        {
            if (member.TypesByName && controller is null && (member.Modifier is null ? !all : all)) return null;
            if (!member.TypesByName && all && !(bare && member.Noun.Equals(Creature))) return null;
            if (bare && !all && qualifier is null && member.Noun is ObjectFilter.HasCardType) return null;
            if (member.Noun.Equals(ObjectFilter.Any) && controller is null && trailingController is null
                && member.Modifier is null && !other && qualifier is not ObjectFilter.HasName) return null;
        }

        var filter = member.Filter;
        if (controller is not null) filter &= controller;
        if (other) filter &= ObjectFilter.Other;
        if (qualifier is not null) filter &= qualifier;
        if (trailingController is not null) filter &= trailingController;
        return filter;
    }

    // CR 108.3, 903.3. Ownership and commander designation are independent of control and copiable values.
    internal const string OwnedCommanderWords = "Commander creatures you own";
    private static readonly ObjectFilter OwnedCommanderCreatures = Creature & new ObjectFilter.IsCommander() & ObjectFilter.OwnedByYou;

    internal static bool IsOwnedCommanderGroup(ObjectFilter filter) => filter == OwnedCommanderCreatures;

    /// <summary>CR 611.3a. A declaration keeps the group as a live selector. Bare plurals need no "all" here.</summary>
    internal static ZoneSelector? ReadDeclarationGroup(string text, bool modifiers = false)
    {
        if (text == OwnedCommanderWords) return (ZoneSelector)Selector.Permanents(OwnedCommanderCreatures);
        var words = text.Split(' ');
        if (!IsTypeWord(words[0].TrimEnd(','))) words[0] = SliceInfo.Lower(words[0]);
        var phrase = new Phrase(text, null);
        var grammar = Grammar.Engine.Start();
        var filter = Group(words, each: false, phrase, grammar, declaration: true, sweep: modifiers,
            withoutKeyword: modifiers);
        if (filter is null)
        {
            var join = Array.IndexOf(words, "and");
            if (join > 0 && join < words.Length - 1 && Group(words[..join], false, phrase, grammar, declaration: true) is { } left
                && Group(words[(join + 1)..], false, phrase, grammar, declaration: true) is { } right)
                filter = left | right;
        }
        return filter is not null && PrintDeclarationGroup(filter, modifiers) is { } printed
            && string.Equals(printed, text, StringComparison.OrdinalIgnoreCase)
            ? (ZoneSelector)Selector.Permanents(filter) : null;
    }

    internal static string? PrintDeclarationGroup(ObjectFilter filter, bool modifiers = false)
    {
        if (filter == OwnedCommanderCreatures) return OwnedCommanderWords;
        try
        {
            return filter is ObjectFilter.Or { A: ObjectFilter.And { A: ObjectFilter.HasCardType { Type: CardType.Creature }, B: ObjectFilter.HasColor },
                B: ObjectFilter.And { A: ObjectFilter.HasCardType { Type: CardType.Creature }, B: ObjectFilter.HasColor } } colors
                ? $"{Phrased(Terms(colors.A), false, declaration: true)} and {Phrased(Terms(colors.B), false, declaration: true)}"
                : Phrased(Terms(filter), false, whole: true, declaration: true, sweep: modifiers);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // CR 614.12: the group of permanents described by a static ability that changes their entry.
    internal static ObjectFilter? ReadEnteringGroup(string text, bool each)
    {
        if (text.Length == 0) return null;
        var words = text.Split(' ');
        if (!IsTypeWord(words[0])) words[0] = SliceInfo.Lower(words[0]);
        return Group(words, each, new Phrase(text, null), Grammar.Engine.Start(), declaration: true, sweep: true);
    }

    internal static string? PrintEnteringGroup(ObjectFilter filter, bool each)
    {
        try
        {
            var text = Phrased(Terms(filter), each, whole: true, declaration: true, sweep: true);
            return each ? text : char.ToUpperInvariant(text[0]) + text[1..];
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private const string AndNotEnchanted = "that aren't enchanted";
    private const string NotEnchanted = "that isn't enchanted";
    private const string NotHistoric = "that's not " + HistoricNoun.Word;
    private const string NoneHistoric = "that aren't " + HistoricNoun.Word;

    private static readonly System.Text.RegularExpressions.Regex ManaValueWords = new(
        @"^(?<group>.+) with mana value (?:(?<n>X|\d+) or (?<way>less|greater)|(?<x>X)|equal to the number of (?<counter>[a-z]+) counters on (?<self>this [a-z]+))$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // CR 120.3, 510.2: the players the turn's record says the source dealt combat damage.
    private const string DealtCombatDamage = " whose controller was dealt combat damage by this creature this turn";

    // "artifacts and enchantments", "artifacts, creatures, and lands": bare type nouns, all plural or all singular.
    private const string ListNoun = "(?:artifact|creature|enchantment|land|planeswalker)";
    private static readonly System.Text.RegularExpressions.Regex NounList = new(
        $"^(?:{ListNoun}(?<s>s?) and {ListNoun}\\k<s>|{ListNoun}(?<p>s?)(?:, {ListNoun}\\k<p>)+, and {ListNoun}\\k<p>)(?= |$)",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// The group a sweep names: the words of "Destroy [words]." that begin with "all" or "each" (CR 608.2c), with an
    /// optional "other", one group or a list of type nouns, an optional controller ("you control", "you don't control",
    /// "your opponents control") and one qualifier, which may be a mana value bound. Null unless the reading prints back as
    /// exactly these words, so no word of them is dropped or widened. This is its own reader: the group of
    /// <see cref="Read"/> is what other families claim lines by.
    /// </summary>
    /// <param name="activated">Whether the words are of an activation, which alone reads "mana value X", "mana value equal to
    /// the number of charge counters on this artifact" and the players its source dealt combat damage.</param>
    internal static Affected.Each? ReadSweepGroup(string text, Majik.Core.CardData.CardEntity? card = null, bool activated = false, bool counted = false, bool damage = false)
    {
        var words = text.Split(' ');
        if (words is not [var head, ..] || head is not ("all" or "each")) return null;
        var each = head == "each";
        var rest = text.Length > head.Length ? text[(head.Length + 1)..] : "";
        var damaged = activated && rest.EndsWith(DealtCombatDamage, StringComparison.Ordinal);
        if (damaged) rest = rest[..^DealtCombatDamage.Length];
        ManaValueBound? manaValue = null;
        if (ManaValueWords.Match(rest) is { Success: true } bounded)
        {
            if (Bound(bounded) is not { } bound || bound.Exactly && !activated) return null;
            manaValue = bound;
            rest = bounded.Groups["group"].Value;
        }

        var other = rest.StartsWith("other ", StringComparison.Ordinal);
        if (other) rest = rest["other ".Length..];
        if (SweepGroup(rest, each, new Phrase(rest, card), counted, damage) is not { } filter) return null;
        if (other) filter &= ObjectFilter.Other;
        if (damaged) filter &= ObjectFilter.ControllerDealtCombatDamageBySource;
        var group = new Affected.Each(Selector.Permanents(filter), distributive: each,
            sourceReference: damaged ? "this creature" : null) { ManaValue = manaValue };
        return PrintSweepGroup(group, counted, damage) == text ? group : null;
    }

    private static ManaValueBound? Bound(System.Text.RegularExpressions.Match words)
    {
        if (words.Groups["x"].Success) return new(QuantityDef.AnnouncedX, AtLeast: false) { Exactly = true };
        if (words.Groups["counter"].Success)
            return CounterWords.Of(words.Groups["counter"].Value) is { Kind: CounterWordKind.Marker } marker
                ? new(new QuantityDef.SourceCounters(marker.Counter, words.Groups["self"].Value), AtLeast: false) { Exactly = true }
                : null;
        var n = words.Groups["n"].Value;
        QuantityDef? value = n == "X" ? QuantityDef.AnnouncedX : Number(n) is { } printed ? QuantityDef.Of(printed) : null;
        return value is null ? null : new(value, AtLeast: words.Groups["way"].Value == "greater");
    }

    private static string? BoundWords(ManaValueBound bound)
    {
        if (bound.Value is QuantityDef.SourceCounters counted)
            return bound.Exactly && CounterWords.Of(counted.Counter) is { Kind: CounterWordKind.Marker } marker
                ? $" with mana value equal to the number of {marker.Word} counters on {counted.PrintedReference}" : null;
        var n = bound.Value == QuantityDef.AnnouncedX ? "X" : bound.Value.Printed is >= 0 and var printed
            ? printed.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        if (n is null) return null;
        return bound.Exactly
            ? n == "X" ? " with mana value X" : null
            : $" with mana value {n} or {(bound.AtLeast ? "greater" : "less")}";
    }

    /// <summary>The group of "destroy [words]" or "exile [words]" as one instruction of an ability (CR 608.2c): a
    /// <see cref="ReadSweepGroup"/> group of the instruction reader's proved wordings. Opponent-controlled groups
    /// are read by the whole spell family. A bound of X needs an announced value.</summary>
    internal static Affected.Each? ReadInstructionGroup(string words, Majik.Core.CardData.CardEntity? card, bool activated = false) =>
        ReadSweepGroup(words, card, activated) is { } group && PrintInstructionGroup(group, activated) == words ? group : null;

    internal static string? PrintInstructionGroup(Affected.Each group, bool activated = false) =>
        (activated || group.ManaValue?.Value != QuantityDef.AnnouncedX) && PrintSweepGroup(group) is { } words
            && !words.Contains(ControllerPhrase.OpposingPlural, StringComparison.Ordinal) ? words : null;

    private const string OnTheBattlefield = " on the battlefield";

    /// <summary>"Creatures on the battlefield" or "Gates you control" after "the number of" (CR 608.2h).</summary>
    internal static Affected.Each? ReadBattlefieldCount(string words, bool singular = false, bool counted = false,
        Majik.Core.CardData.CardEntity? card = null)
    {
        var location = counted ? words.IndexOf(OnTheBattlefield, StringComparison.Ordinal)
            : words.EndsWith(OnTheBattlefield, StringComparison.Ordinal) ? words.Length - OnTheBattlefield.Length : -1;
        if (location < 0 && !(counted ? words.Contains(" control", StringComparison.Ordinal)
                : words.EndsWith(" you control", StringComparison.Ordinal) || HasControlledPowerQualifier(words)
                || words.EndsWith(OpponentsControl, StringComparison.Ordinal))
            && !EntryHistoryPhrase.HasRelativeClause(words)) return null;
        var group = ReadSweepGroup((singular ? "each " : "all ")
            + (location < 0 ? words : words.Remove(location, OnTheBattlefield.Length)), card, counted: counted);
        return group is { ManaValue: null } && PrintBattlefieldCount(group, counted) == words ? group : null;
    }

    private const string OpponentsControl = " your opponents control";

    internal static string? PrintBattlefieldCount(Affected.Each group, bool counted = false)
    {
        if (group.ManaValue is not null || PrintSweepGroup(group, counted) is not { } printed) return null;
        var words = printed[(group.Distributive ? "each ".Length : "all ".Length)..];
        if (words.EndsWith(" you control", StringComparison.Ordinal) || HasControlledPowerQualifier(words)
            || words.EndsWith(OpponentsControl, StringComparison.Ordinal)
            || EntryHistoryPhrase.HasRelativeClause(words)
            || counted && (words.Contains(" you control ", StringComparison.Ordinal)
                || words.Contains(" your opponents control", StringComparison.Ordinal))) return words;
        if (words.Contains(" control", StringComparison.Ordinal)) return null;
        var with = counted ? words.IndexOf(" with ", StringComparison.Ordinal) : -1;
        return with < 0 ? words + OnTheBattlefield : words.Insert(with, OnTheBattlefield);
    }

    private static bool HasControlledPowerQualifier(string words)
    {
        const string controller = " you control ";
        var index = words.IndexOf(controller, StringComparison.Ordinal);
        if (index < 0) return false;
        var quality = words[(index + controller.Length)..];
        return ReadBaseSize(quality) is not null || PermanentPhrase.ReadPower(quality) is not null;
    }

    private const string BaseSizeWords = "with base power and toughness ";

    private static ObjectFilter.BaseSize? ReadBaseSize(string text)
    {
        if (!text.StartsWith(BaseSizeWords, StringComparison.Ordinal)) return null;
        var pair = text[BaseSizeWords.Length..].Split('/');
        return pair is [var p, var t] && int.TryParse(p, out var power) && int.TryParse(t, out var toughness)
            && PrintBaseSize(new(power, toughness)) == text ? new(power, toughness) : null;
    }

    private static string PrintBaseSize(ObjectFilter.BaseSize size) =>
        FormattableString.Invariant($"{BaseSizeWords}{size.Power}/{size.Toughness}");

    // One group after "all"/"each" and "other": members, then the controller, then one qualifier.
    private static ObjectFilter? SweepGroup(string text, bool each, Phrase phrase, bool counted = false, bool damage = false)
    {
        if (text.Length == 0) return null;
        ObjectFilter filter;
        string tail;
        if (NounList.Match(text) is { Success: true } list)
        {
            var nouns = list.Value.Split([", and ", " and ", ", "], StringSplitOptions.None);
            var types = new List<ObjectFilter>(nouns.Length);
            foreach (var noun in nouns)
            {
                var singular = each || !noun.EndsWith('s') ? noun : noun[..^1];
                if (!CardTypeWords.TryParse(singular, out var type) || noun != (each ? singular : singular + "s")) return null;
                types.Add(ObjectFilter.Is(type));
            }
            if (types.Distinct().Count() != types.Count) return null;
            filter = types.Aggregate((a, b) => a | b);
            tail = text[list.Length..].TrimStart();
        }
        else
        {
            var words = text.Split(' ');
            var i = 0;
            if (Member(words, ref i, each, sweep: true, recent: EntryHistoryPhrase.HasRelativeClause(text), counted: counted, damage: damage) is not { } member)
                return null;
            filter = member.Filter;
            tail = string.Join(' ', words[i..]);
        }

        if (ControllerPhrase.ReadGroupRider(ref tail) is { } controller) filter &= controller;
        if (tail.Length == 0) return filter;
        // CR 201.2a. The qualifier matches the current name. Remove a trailing controller before reading the name.
        if (NamedQualifier(tail) is not null)
        {
            var namedController = ReadNamedController(ref tail);
            if (NamedQualityWords.ReadName(tail.AsSpan(NamedWords.Length), phrase.Card) is not { } named) return null;
            var qualified = filter & named;
            return namedController is null ? qualified : qualified & namedController;
        }
        return SweepQualifier(tail, each, phrase) is { } qualifier ? filter & qualifier : null;
    }

    private static ObjectFilter? SweepQualifier(string text, bool each, Phrase phrase)
    {
        if (text == (each ? NotEnchanted : AndNotEnchanted)) return !Enchanted;
        if (text == (each ? NotHistoric : NoneHistoric)) return !ObjectFilter.Historic;
        if (text == (each ? "with no counters on it" : "with no counters on them")) return !ObjectFilter.HasCounters();
        if (text == (each ? "without a +1/+1 counter on it" : "without a +1/+1 counter on them"))
            return !ObjectFilter.HasCounters(CounterType.PlusOnePlusOne);
        var grammar = Grammar.Engine.Start();
        if (text.StartsWith("without ", StringComparison.Ordinal))
        {
            var keyword = text["without ".Length..];
            return keyword.StartsWith("protection from ", StringComparison.Ordinal)
                || grammar.Read<Layers.AbilityDef.Keyword>(NodeKind.Keyword, phrase with { Text = keyword }) is null
                ? null : !ObjectFilter.HasKeyword(keyword);
        }
        return Qualifier(text, new Words(ObjectFilter.Any, null, false, false), each, phrase, grammar, declaration: false);
    }

    /// <summary>The word before a noun that only a sweep's group takes: "tapped", or "non" and what the permanents
    /// must not be ("nonland", "nontoken", "nonbasic", "nonwhite", "non-Aura").</summary>
    private static ObjectFilter? SweepModifier(string word)
    {
        if (word == "tapped") return StaticClause.StatusFilter(word);
        if (word == "basic") return ObjectFilter.Is(CardSupertype.Basic);
        if (word.StartsWith("non-", StringComparison.Ordinal))
            return SubtypeOf(word["non-".Length..]) is { } subtype ? !ObjectFilter.Is(subtype) : null;
        if (!word.StartsWith("non", StringComparison.Ordinal)) return null;
        return Denied(word["non".Length..]) is { } denied ? !denied : null;
    }

    private static ObjectFilter? Denied(string word) => word switch
    {
        "artifact" => ObjectFilter.Is(CardType.Artifact),
        "creature" => Creature,
        "enchantment" => ObjectFilter.Is(CardType.Enchantment),
        "land" => ObjectFilter.Is(CardType.Land),
        "token" => ObjectFilter.Token,
        "basic" => ObjectFilter.Is(CardSupertype.Basic),
        "snow" => ObjectFilter.Is(CardSupertype.Snow),
        _ => Colors.Contains(word) ? ObjectFilter.Is(Enum.Parse<ManaColor>(word, ignoreCase: true)) : null,
    };

    private static string? DeniedWord(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Artifact } => "nonartifact",
        ObjectFilter.HasCardType { Type: CardType.Creature } => "noncreature",
        ObjectFilter.HasCardType { Type: CardType.Enchantment } => "nonenchantment",
        ObjectFilter.HasCardType { Type: CardType.Land } => "nonland",
        ObjectFilter.IsAToken => "nontoken",
        ObjectFilter.HasCardSupertype { Supertype: CardSupertype.Basic } => "nonbasic",
        ObjectFilter.HasCardSupertype { Supertype: CardSupertype.Snow } => "nonsnow",
        ObjectFilter.HasColor c => "non" + c.Color.ToString().ToLowerInvariant(),
        ObjectFilter.HasCardSubtype s => "non-" + s.Subtype,
        _ => null,
    };

    /// <summary>The words <see cref="ReadSweepGroup"/> reads as this group, or null when it has none.</summary>
    internal static string? PrintSweepGroup(Affected.Each group, bool counted = false, bool damage = false)
    {
        if (group.Filter is not ZoneSelector { Zone: Zones.ZoneType.Battlefield } selector) return null;
        var terms = Terms(selector.Filter).ToList();
        var other = terms.Remove(ObjectFilter.Other);
        var damaged = terms.Remove(ObjectFilter.ControllerDealtCombatDamageBySource);
        var bound = "";
        if (group.ManaValue is { } manaValue)
        {
            if (BoundWords(manaValue) is not { } clause) return null;
            bound = clause;
        }
        if (damaged) bound += DealtCombatDamage;
        try
        {
            var words = Phrased(terms, group.Distributive, whole: true, sweep: true, counted: counted, damage: damage);
            return $"{(group.Distributive ? "each " : "all ")}{(other ? "other " : "")}{words}{bound}";
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Two groups that share one "you control": the union, so a permanent that is in both is in it once.</summary>
    private static ObjectFilter? Joined(string[] words, bool each)
    {
        if (words.Length < 5 || words[^2] != "you" || words[^1] != "control") return null;
        var i = 0;
        if (Member(words, ref i, each) is not { } first) return null;
        // Two bare subtypes form a single noun, including when a status qualifies it.
        if (i == words.Length - 2 && first.Noun is ObjectFilter.Or) return first.Filter & ObjectFilter.YouControl;
        if (i >= words.Length || words[i] != "and") return null;
        i++;
        if (Member(words, ref i, each) is not { } second || i != words.Length - 2) return null;
        // A supertype qualifies coordinated card types ("legendary creatures and planeswalkers").
        // Separately modified branches retain their own modifiers ("red creatures and white creatures").
        var both = first.Modifier is ObjectFilter.HasCardSupertype && second.Modifier is null
            && first.Noun is ObjectFilter.HasCardType && second.Noun is ObjectFilter.HasCardType
            ? ((first with { Modifier = null }).Filter | second.Filter) & first.Modifier
            : first.Filter | second.Filter;
        return both & ObjectFilter.YouControl;
    }

    /// <summary>The word before a noun and the noun. <see cref="TypesByName"/>: the noun is creature types, with no "creature".</summary>
    private sealed record Words(ObjectFilter Noun, ObjectFilter? Modifier, bool Token, bool TypesByName)
    {
        public ObjectFilter Filter
        {
            get
            {
                var filter = Noun;
                if (Modifier is not null) filter &= Modifier;
                return Token ? filter & ObjectFilter.Token : filter;
            }
        }
    }

    private static Words? Member(string[] words, ref int i, bool each, bool sweep = false, bool declaration = false, bool recent = false, bool counted = false, bool damage = false)
    {
        if (i >= words.Length) return null;
        var modifier = words[i] switch
        {
            "untapped" when counted || damage => !ObjectFilter.Tapped,
            "tapped" when counted => ObjectFilter.Tapped,
            "nonlegendary" when damage => !ObjectFilter.Is(CardSupertype.Legendary),
            "transformed" when counted => new ObjectFilter.IsTransformed(),
            "modified" when counted => new ObjectFilter.IsModified(),
            _ => null,
        };
        if (sweep && words[i] == "noncreature," && i + 1 < words.Length && words[i + 1] == "nonland")
        {
            modifier = !Creature & !ObjectFilter.Is(CardType.Land);
            i++;
        }
        modifier ??= words[i] == "artifact" && (i + 1 == words.Length
            || words[i + 1] is "and" or "you" or "your" or "with" or "named")
            ? null : Modifier(words[i]) ?? (sweep ? SweepModifier(words[i]) : null);
        if (modifier is not null) i++;
        if (i >= words.Length) return null;

        var creature = each ? "creature" : "creatures";
        var word = words[i];
        var next = i + 1 < words.Length ? words[i + 1] : null;
        if (!each && word == "creature" && next == "tokens" || each && word == "creature" && next == "token")
        {
            i += 2;
            return new Words(Creature, modifier, Token: true, TypesByName: false);
        }

        if (counted && word == (each ? "token" : "tokens"))
        {
            i++;
            return new Words(ObjectFilter.Any, modifier, Token: true, TypesByName: false);
        }
        if (counted && next == (each ? "token" : "tokens") && TypeNamed(word, each: true) is { } tokenType)
        {
            i += 2;
            return new Words(ObjectFilter.Is(tokenType), modifier, Token: true, TypesByName: true);
        }

        if (word == creature) { i++; return new Words(Creature, modifier, false, false); }
        if (word == (each ? "permanent" : "permanents")) { i++; return new Words(ObjectFilter.Any, modifier, false, false); }
        if (next == creature && SubtypeOf(word) is { } single)
        {
            i += 2;
            return new Words(Creature & ObjectFilter.Is(single), modifier, false, false);
        }

        if (CardTypeNamed(word, each) is { } cardType)
        {
            i++;
            return new Words(ObjectFilter.Is(cardType), modifier, false, false);
        }

        if (declaration && !each && SubtypeList(words, ref i) is { } list)
            return new Words(list, modifier, false, TypesByName: true);
        if (each && recent && TypeAlternatives(words, ref i) is { } alternatives)
            return new Words(alternatives, modifier, false, TypesByName: true);

        if (TypeNamed(word, each) is not { } first) return null;
        i++;
        var types = ObjectFilter.Is(first);
        // "Goblins and Orcs": two types in the plural are one noun. "Each ... and ..." is two groups.
        if (!each && i + 1 < words.Length && words[i] == "and" && TypeNamed(words[i + 1], each) is { } second)
        {
            types |= ObjectFilter.Is(second);
            i += 2;
        }

        return new Words(types, modifier, false, TypesByName: true);
    }

    // A declaration can name three or more creature types in one noun, with a shared controller (CR 109.5).
    private static ObjectFilter? SubtypeList(string[] words, ref int index)
    {
        ObjectFilter? types = null;
        var i = index;
        while (i < words.Length && words[i].EndsWith(',') && SubtypeByPlural(words[i][..^1]) is { } type)
        {
            var filter = ObjectFilter.Is(type);
            types = types is null ? filter : types | filter;
            i++;
        }

        if (types is null || i - index < 2 || i + 1 >= words.Length || words[i] != "and"
            || SubtypeByPlural(words[i + 1]) is not { } last) return null;
        index = i + 2;
        return types | ObjectFilter.Is(last);
    }

    // "Each Frog, Rabbit, Raccoon, or Squirrel": a shared qualifier applies to every listed subtype.
    private static ObjectFilter? TypeAlternatives(string[] words, ref int index)
    {
        var current = index;
        ObjectFilter? types = null;
        while (current < words.Length && words[current].EndsWith(',')
            && TypeNamed(words[current][..^1], each: true) is { } type)
        {
            var filter = ObjectFilter.Is(type);
            types = types is null ? filter : types | filter;
            current++;
        }
        if (types is null || current - index < 2 || current + 1 >= words.Length || words[current] != "or"
            || TypeNamed(words[current + 1], each: true) is not { } last) return null;
        index = current + 2;
        return types | ObjectFilter.Is(last);
    }

    private static CardType? CardTypeNamed(string word, bool each)
    {
        var singular = !each && word.EndsWith('s') ? word[..^1] : word;
        return word == (each ? singular : singular + "s") && CardTypeWords.TryParse(singular, out var type)
            && type is CardType.Artifact or CardType.Battle or CardType.Enchantment or CardType.Land or CardType.Planeswalker
            && type.ToString().Equals(singular, StringComparison.OrdinalIgnoreCase)
                ? type : null;
    }

    // Subtype nouns keep the capital and name the subtype independently of card type (CR 205.3).
    private static CardSubtype? TypeNamed(string word, bool each)
    {
        if (!each) return Plurals.TryGetValue(word, out var plural) ? plural : null;
        return SubtypeOf(word) is { } type && SubtypeClasses.IsPermanentSubtype(type)
            ? type : null;
    }

    // A type keeps its capital at the start of a sentence; every other word is read in lower case.
    private static bool IsTypeWord(string word) => Plurals.ContainsKey(word) || SubtypeOf(word) is not null;

    /// <summary>The subtype a permanent is named by in the singular ("a Klingon", "an Aura"), with its capital (CR 205.3).</summary>
    internal static CardSubtype? PermanentSubtype(string word) => TypeNamed(word, each: true);

    private static CardSubtype? SubtypeOf(string word) =>
        word.Length > 0 && char.IsUpper(word[0]) && Enum.TryParse<CardSubtype>(word, ignoreCase: false, out var sub) && sub.ToString() == word ? sub : null;

    private static ObjectFilter? Modifier(string word)
    {
        if (word == "attacking") return ObjectFilter.Attacking;
        if (word == "blocking") return new ObjectFilter.Blocking();
        if (word == "blocked") return ObjectFilter.Blocked;
        if (word is "equipped" or "enchanted") return StaticClause.StatusFilter(word);
        if (word == "artifact") return ObjectFilter.Is(CardType.Artifact);
        if (word == "snow") return ObjectFilter.Is(CardSupertype.Snow);
        if (word == "legendary") return ObjectFilter.Is(CardSupertype.Legendary);
        if (HistoricNoun.Read(word) is { } historic) return historic;
        if (word == "colorless") return TargetPhraseFamily.Colorless;
        if (Size.Match(word) is { Success: true } size
            && Number(size.Groups[1].Value) is { } power && Number(size.Groups[2].Value) is { } toughness)
            return new ObjectFilter.ExactPt(power, toughness);
        return Colors.Contains(word) ? ObjectFilter.Is(Enum.Parse<ManaColor>(word, ignoreCase: true)) : null;
    }

    private static int? Number(string digits) =>
        (digits.Length == 1 || digits[0] != '0') &&
        int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value : null;

    internal const string NamedWords = "named ";

    internal static string? NamedQualifier(string text) =>
        text.StartsWith(NamedWords, StringComparison.Ordinal) ? text[NamedWords.Length..] : null;

    private static ObjectFilter? ReadNamedController(ref string tail)
    {
        const string yours = " " + ControllerPhrase.Yours;
        if (!tail.EndsWith(yours, StringComparison.Ordinal)) return null;
        tail = tail[..^yours.Length];
        return ObjectFilter.YouControl;
    }

    /// <summary>What follows the noun and the controller: what the group's permanents are held to.</summary>
    private static ObjectFilter? Qualifier(string text, Words member, bool each, Phrase phrase, IGrammar grammar, bool declaration)
    {
        if (EntryHistoryPhrase.Read(text) is { } entry) return entry;
        if (NamedQualifier(text) is { } name) return NamedQualityWords.ReadName(name, phrase.Card);

        if (each && member.Noun.Equals(Creature) && ThatIs.Match(text) is { Success: true } either
            && SubtypeOf(either.Groups[2].Value) is { } one && SubtypeOf(either.Groups[4].Value) is { } two
            && either.Groups[1].Value == LineText.Article(either.Groups[2].Value)
            && either.Groups[3].Value == LineText.Article(either.Groups[4].Value))
            return ObjectFilter.Is(one) | ObjectFilter.Is(two);

        if (text == CounterQualifierWords(null, each)) return ObjectFilter.HasCounters();
        if (text == CounterQualifierWords(CounterType.PlusOnePlusOne, each)) return ObjectFilter.HasCounters(CounterType.PlusOnePlusOne);
        if (declaration && text == CounterQualifierWords(CounterType.MinusOneMinusOne, each)) return ObjectFilter.HasCounters(CounterType.MinusOneMinusOne);
        if (declaration && StaticClause.StatusQualifier(text, each) is { } status) return status;
        if (declaration && text == "with power less than this creature's power") return ObjectFilter.PowerLessThanSource;
        if (!declaration && ReadBaseSize(text) is { } baseSize) return baseSize;
        if (PermanentPhrase.ReadPower(text) is { } power) return power;
        if (!text.StartsWith("with ", StringComparison.Ordinal)) return null;
        var list = text["with ".Length..];
        var keywords = list.Split([", and/or ", " and/or ", ", "], StringSplitOptions.None);
        if (KeywordList(keywords) != list) return null;
        ObjectFilter? any = null;
        foreach (var keyword in keywords)
        {
            if (keyword.StartsWith("protection from ", StringComparison.Ordinal)
                || grammar.Read<Layers.AbilityDef.Keyword>(NodeKind.Keyword, phrase with { Text = keyword }) is null) return null;
            any = any is null ? ObjectFilter.HasKeyword(keyword) : any | ObjectFilter.HasKeyword(keyword);
        }

        return any;
    }

    private static string CounterQualifierWords(CounterType? kind, bool each)
    {
        var sign = kind is null ? "" : kind == CounterType.PlusOnePlusOne ? "+1/+1 " : "-1/-1 ";
        return each ? $"with a {sign}counter on it" : $"with {sign}counters on them";
    }

    private static string KeywordList(IReadOnlyList<string> keywords) => keywords.Count switch
    {
        1 => keywords[0],
        2 => $"{keywords[0]} and/or {keywords[1]}",
        _ => $"{string.Join(", ", keywords.Take(keywords.Count - 1))}, and/or {keywords[^1]}",
    };

    public string Render(Affected.Each node, IRenderer renderer)
    {
        if (node.Filter is not ZoneSelector { Zone: Zones.ZoneType.Battlefield } selector)
            throw new InvalidOperationException("A group subject selects permanents on the battlefield.");
        var filter = selector.Filter;
        if (filter.Equals(AuraCreatures)) return AuraGroup;
        if (filter.Equals(SourceAndNamesakes)) return (node.SourceReference ?? SelfReference.Mark) + AndNamesakes;
        var terms = Terms(filter).ToList();
        var each = node.Distributive;

        if (terms.OfType<ObjectFilter.Or>().FirstOrDefault(IsUnion) is { } union)
        {
            if (!terms.Remove(ObjectFilter.YouControl) || !terms.Remove(union))
                throw new InvalidOperationException("Joined groups require a shared controller.");
            var left = Phrased(Terms(union.A).Concat(terms), each);
            var words = $"{left} and {Phrased(Terms(union.B), each)} you control";
            if (!filter.Equals(Joined(words.Split(' '), each)))
                throw new InvalidOperationException("The printed modifier would have a different scope.");
            return (each ? "each " : "") + words;
        }

        return (each ? "each " : "") + Phrased(terms, each, whole: true);
    }

    /// <summary>The noun an event names (<see cref="PermanentPhrase"/>): one noun with the word before it and the qualifier after
    /// it, with no controller and no "another". Nontoken and the other "non" words are read here; a status that changes is not.
    /// Null unless every word is read.</summary>
    internal static ObjectFilter? ReadEventNoun(string[] words, bool plural, Phrase phrase, bool atAttack = false)
    {
        var i = 0;
        var each = !plural;
        // Token status qualifies the whole noun, including a noun with its own modifier (CR 111.1, 205.4).
        var nontoken = words is ["nontoken", ..];
        if (nontoken) i++;
        if (Member(words, ref i, each, sweep: true, counted: atAttack) is not { } member) return null;
        var filter = nontoken ? member.Filter & !ObjectFilter.Token : member.Filter;
        if (i == words.Length) return filter;
        var tail = string.Join(' ', words[i..]);
        var qualifier = atAttack ? tail switch
        {
            "that's enchanted or equipped" => Enchanted | Equipped,
            "with power equal to its toughness" => new ObjectFilter.PowerEqualsToughness(),
            "with toxic" => ObjectFilter.HasKeyword("Toxic"),
            _ when tail.StartsWith("without ", StringComparison.Ordinal) => SweepQualifier(tail, each, phrase),
            _ => Qualifier(tail, member, each, phrase, Grammar.Engine.Start(), declaration: false),
        } : Qualifier(tail, member, each, phrase, Grammar.Engine.Start(), declaration: false);
        return qualifier is not null ? filter & qualifier : null;
    }

    /// <summary>The words <see cref="ReadEventNoun"/> reads as this filter, with the words of the controller between the noun and
    /// its qualifier. Throws when the filter is not a noun these words say.</summary>
    internal static string PrintEventNoun(ObjectFilter what, bool plural, string? controllerWords, bool atAttack = false)
    {
        if (atAttack && what is ObjectFilter.And(var noun, var qualifier))
        {
            var words = qualifier switch
            {
                ObjectFilter.Or(var a, var b) when a == Enchanted && b == Equipped => "that's enchanted or equipped",
                ObjectFilter.PowerEqualsToughness => "with power equal to its toughness",
                ObjectFilter.WithKeyword { Keyword: "Toxic" } => "with toxic",
                _ => null,
            };
            if (words is not null) return PrintEventNoun(noun, plural, controllerWords, atAttack) + " " + words;
        }
        return Phrased(Terms(what), each: !plural, whole: true, sweep: true, controllerWords: controllerWords, counted: atAttack);
    }

    /// <summary>An "or" of two groups, not of two types or of two keywords.</summary>
    private static bool IsUnion(ObjectFilter.Or or) =>
        !Alternatives(or).All(a => a is ObjectFilter.HasCardSubtype) && !Alternatives(or).All(a => a is ObjectFilter.WithKeyword);

    /// <summary>The words of one group's terms. Each term has one place in the phrase: a second one for a place, or a term with
    /// none, is a filter these words do not say.</summary>
    private static string Phrased(IEnumerable<ObjectFilter> terms, bool each, bool whole = false, bool declaration = false,
        bool sweep = false, string? controllerWords = null, bool counted = false, bool damage = false)
    {
        bool other = false, mine = false, token = false, nontoken = false, creature = false, permanent = false, artifact = false;
        CardType? cardType = null;
        string? mod = null, qualifier = null, controller = null;
        var nameBeforeController = false;
        List<CardSubtype>? types = null;
        List<CardType>? listed = null;
        void Fill(ref string? place, string words) =>
            place = place is null ? words : throw new InvalidOperationException($"\"{place}\" and \"{words}\" have one place in a group.");
        foreach (var term in terms)
        {
            switch (term)
            {
                case ObjectFilter.AnyObject when !permanent: permanent = true; break;
                case ObjectFilter.NotTheSource when whole && !other: other = true; break;
                case ObjectFilter.ControlledByYou when whole && !mine:
                    mine = true; Fill(ref controller, ControllerPhrase.Yours); break;
                case ObjectFilter.ControlledByAnOpponent when whole && (declaration || sweep):
                    Fill(ref controller, ControllerPhrase.OpposingPlural); break;
                case ObjectFilter.Not { A: ObjectFilter.ControlledByYou } when whole && (declaration || sweep):
                    Fill(ref controller, ControllerPhrase.Different); break;
                case ObjectFilter.Not { A: ObjectFilter.IsHistoricObject } when sweep:
                    Fill(ref qualifier, each ? NotHistoric : NoneHistoric); break;
                case ObjectFilter.Not { A: ObjectFilter.WithAttached a } when sweep && a.Equals(Enchanted):
                    Fill(ref qualifier, each ? NotEnchanted : AndNotEnchanted); break;
                case ObjectFilter.Not { A: ObjectFilter.WithCounters { Kind: null, AtLeast: 1 } } when sweep:
                    Fill(ref qualifier, each ? "with no counters on it" : "with no counters on them"); break;
                case ObjectFilter.Not { A: ObjectFilter.WithCounters { AtLeast: 1 } counters }
                    when sweep && counters.Kind == CounterType.PlusOnePlusOne:
                    Fill(ref qualifier, each ? "without a +1/+1 counter on it" : "without a +1/+1 counter on them"); break;
                case ObjectFilter.Not { A: ObjectFilter.WithKeyword k } when sweep: Fill(ref qualifier, "without " + k.Keyword); break;
                case ObjectFilter.Not { A: ObjectFilter.IsAToken } when sweep && !nontoken: nontoken = true; break;
                case ObjectFilter.Not n when sweep && n.A is not ObjectFilter.IsAToken && DeniedWord(n.A) is { } denied:
                    if (mod == "noncreature" && denied == "nonland") mod += ", " + denied;
                    else Fill(ref mod, denied);
                    break;
                case ObjectFilter.Not { A: ObjectFilter.IsTappedNow } when counted || damage: Fill(ref mod, "untapped"); break;
                case ObjectFilter.IsTappedNow when counted: Fill(ref mod, "tapped"); break;
                case ObjectFilter.Not { A: ObjectFilter.HasCardSupertype { Supertype: CardSupertype.Legendary } } when damage:
                    Fill(ref mod, "nonlegendary"); break;
                case ObjectFilter.IsTransformed when counted: Fill(ref mod, "transformed"); break;
                case ObjectFilter.IsModified when counted: Fill(ref mod, "modified"); break;
                case ObjectFilter.IsTappedNow when sweep:
                    Fill(ref mod, StaticClause.StatusWord(term)!); break;
                case ObjectFilter.Or when sweep && listed is null && Alternatives(term).All(a => a is ObjectFilter.HasCardType):
                    listed = [.. Alternatives(term).Select(a => ((ObjectFilter.HasCardType)a).Type)]; break;
                case ObjectFilter.IsAToken when !token: token = true; break;
                case ObjectFilter.IsAttackingNow: Fill(ref mod, "attacking"); break;
                case ObjectFilter.EnteredThisTurn entry: Fill(ref qualifier, EntryHistoryPhrase.Write(entry)); break;
                case ObjectFilter.Blocking: Fill(ref mod, "blocking"); break;
                case ObjectFilter.IsBlockedNow: Fill(ref mod, "blocked"); break;
                case ObjectFilter.WithAttached a when a.Equals(Equipped): Fill(ref mod, StaticClause.StatusWord(term)!); break;
                case ObjectFilter.WithAttached a when a.Equals(Enchanted):
                    if (declaration) Fill(ref qualifier, EnchantedQualifier);
                    else Fill(ref mod, StaticClause.StatusWord(term)!);
                    break;
                case ObjectFilter.ExactPt pt: Fill(ref mod, $"{pt.Power}/{pt.Toughness}"); break;
                case ObjectFilter.HasCardType { Type: CardType.Artifact } when !artifact: artifact = true; break;
                case ObjectFilter.IsHistoricObject: Fill(ref mod, HistoricNoun.Word); break;
                case ObjectFilter.HasCardSupertype s: Fill(ref mod, s.Supertype.ToString().ToLowerInvariant()); break;
                case ObjectFilter.HasColor c: Fill(ref mod, c.Color.ToString().ToLowerInvariant()); break;
                case ObjectFilter.Not when term.Equals(TargetPhraseFamily.Colorless): Fill(ref mod, "colorless"); break;
                case ObjectFilter.HasCardType { Type: CardType.Creature } when !creature: creature = true; break;
                case ObjectFilter.HasCardType t when cardType is null && t.Type is CardType.Battle or CardType.Enchantment
                    or CardType.Land or CardType.Planeswalker: cardType = t.Type; break;
                case ObjectFilter.HasCardSubtype or ObjectFilter.Or when types is null && Alternatives(term).All(a => a is ObjectFilter.HasCardSubtype):
                    types = [.. Alternatives(term).Select(a => ((ObjectFilter.HasCardSubtype)a).Subtype)];
                    break;
                case ObjectFilter.WithCounters c when whole && c.AtLeast == 1 && (c.Kind is null || c.Kind == CounterType.PlusOnePlusOne
                    || declaration && c.Kind == CounterType.MinusOneMinusOne):
                    Fill(ref qualifier, CounterQualifierWords(c.Kind, each)); break;
                case ObjectFilter.LowerPowerThanSource when declaration:
                    Fill(ref qualifier, "with power less than this creature's power"); break;
                case ObjectFilter.PowerCompared p when whole: Fill(ref qualifier, PermanentPhrase.PowerWords(p)); break;
                case ObjectFilter.BaseSize b when whole && !declaration: Fill(ref qualifier, PrintBaseSize(b)); break;
                case ObjectFilter.HasName n when whole:
                    nameBeforeController = controller is null;
                    Fill(ref qualifier, NamedQualityWords.Qualifier(n)); break;
                case ObjectFilter.WithKeyword or ObjectFilter.Or when whole && Alternatives(term).All(a => a is ObjectFilter.WithKeyword):
                    Fill(ref qualifier, "with " + KeywordList([.. Alternatives(term).Select(a => ((ObjectFilter.WithKeyword)a).Keyword)]));
                    break;
                default: throw new InvalidOperationException($"{term.GetType().Name} is not a group this family reads.");
            }
        }

        if (controllerWords is not null) Fill(ref controller, controllerWords);
        if (artifact)
        {
            if (creature || permanent || types is not null || counted && token) Fill(ref mod, "artifact");
            else if (cardType is null) cardType = CardType.Artifact;
            else throw new InvalidOperationException("The group has two card type nouns.");
        }
        if (permanent && (creature || types is not null) || token && !counted && (!creature || types is not null)
            || cardType is not null && (creature || permanent || types is not null))
            throw new InvalidOperationException("The group noun cannot express all of these filter terms.");

        string noun;
        var byName = types is not null && !creature;
        if (listed is not null)
        {
            if (creature || permanent || token || nontoken || artifact || cardType is not null || types is not null || mod is not null)
                throw new InvalidOperationException("A list of types takes no other noun or word before it.");
            var names = listed.Select(t => t.ToString().ToLowerInvariant() + (each ? "" : "s")).ToList();
            noun = names.Count == 2
                ? $"{names[0]} and {names[1]}"
                : $"{string.Join(", ", names.Take(names.Count - 1))}, and {names[^1]}";
        }
        else if (counted && token && types is { Count: 1 } && !creature)
            noun = $"{types[0]} {(each ? "token" : "tokens")}";
        else if (counted && token && permanent) noun = each ? "token" : "tokens";
        else if (byName)
        {
            var names = types!.Select(t => each ? t.ToString() : Plural(t)).ToArray();
            noun = declaration && names.Length > 2
                ? $"{string.Join(", ", names[..^1])}, and {names[^1]}"
                : each && names.Length > 2 && EntryHistoryPhrase.Read(qualifier ?? "") is not null
                    ? $"{string.Join(", ", names[..^1])}, or {names[^1]}"
                : string.Join(" and ", names);
        }
        else if (types is { Count: 1 }) noun = $"{types[0]} {(each ? "creature" : "creatures")}";
        else if (types is { Count: 2 } && each && qualifier is null)
        {
            noun = "creature";
            qualifier = $"that's {LineText.Article(types[0].ToString())} {types[0]} or {LineText.Article(types[1].ToString())} {types[1]}";
        }
        else if (types is not null) throw new InvalidOperationException("These creature types are not a group this family reads.");
        else if (cardType is { } type) noun = type.ToString().ToLowerInvariant() + (each ? "" : "s");
        else if (permanent) noun = each ? "permanent" : "permanents";
        else if (creature) noun = token ? (each ? "creature token" : "creature tokens") : each ? "creature" : "creatures";
        else throw new InvalidOperationException("A group has a noun.");

        // "All" says a group that nothing else says is one: all creatures, or all of a creature type.
        var all = !declaration && !sweep && whole && !each && !mine && mod is null
            && (byName || !other && !token && !permanent && types is null && (qualifier is null || qualifier.StartsWith("with ", StringComparison.Ordinal)));
        if (nameBeforeController) (controller, qualifier) = (qualifier, controller);
        return string.Join(' ', new[] { all ? "all" : null, other ? "other" : null, nontoken ? "nontoken" : null, mod, noun, controller, qualifier }
            .Where(w => w is not null));
    }

    private static IEnumerable<ObjectFilter> Alternatives(ObjectFilter filter) =>
        filter is ObjectFilter.Or or ? Alternatives(or.A).Concat(Alternatives(or.B)) : [filter];

    private static IEnumerable<ObjectFilter> Terms(ObjectFilter filter) =>
        filter is ObjectFilter.And and ? Terms(and.A).Concat(Terms(and.B)) : [filter];
}
