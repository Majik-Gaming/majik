using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "target creature", "another target creature you control", "target attacking Zombie": one requirement of an ability's
/// targets (CR 115.1, 601.2c, 602.2b). The permanent selector holds the type, colour,
/// status and controller terms. The source-exclusion rule and cardinality belong to the
/// target slot. Rendering reads those fields independently of the prompt's display label.
/// </summary>
public sealed class TargetPhraseFamily : INodeFamily<TargetSpec>
{
    public string Id => "filter.target";

    public NodeKind Kind => NodeKind.Filter;

    public Type NodeType => typeof(TargetSpec);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 601.2c", "CR 602.2b", "CR 608.2b"],
        Item = SliceInfo.Item,
        Form = ProofForm.Scenarios,
        Exclusions = [new ScenarioExclusion(Scenario.Replacement, "CR 115.1, 614.1: choosing a target is the controller's choice as the ability is put on the stack, not an event a replacement effect modifies")],
    };

    private const string ExactX = "X ";
    private const string UpToX = "up to X ";
    private const string WhereX = ", where X is ";

    public TargetSpec? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text.StartsWith(ExactX, StringComparison.Ordinal) ? phrase.Text : SliceInfo.Lower(phrase.Text);
        var label = text;
        QuantityDef? maximum = null;
        if (text.StartsWith(UpToX, StringComparison.Ordinal))
        {
            var binding = phrase.Text.IndexOf(WhereX, StringComparison.Ordinal);
            if (binding < 0)
            {
                if (!phrase.ExactX || !AnnouncesComparisonX(phrase)) return null;
                maximum = QuantityDef.AnnouncedX;
            }
            else
            {
                if (grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = phrase.Text[(binding + WhereX.Length)..] })
                    is not { } amount || !CountQuantityFamily.IsCounted(amount)) return null;
                maximum = amount;
                text = text[..binding];
                label = text + WhereX + CountQuantityFamily.CountedWords(amount);
            }
        }
        // CR 115.1 — one player, or one opponent, each perhaps with a planeswalker: no characteristic filter, so the phrase
        // itself is the requirement.
        if (PlayerTarget(text) is { } player) return player;
        var target = text.IndexOf("target ", StringComparison.Ordinal);
        if (target < 0) return null;
        var prefix = text[..target];
        var body = text[(target + "target ".Length)..];
        var comparison = AnnouncedXComparison.SplitSuffix(ref body);
        var exactX = prefix is ExactX or "X other ";
        // CR 107.3a, 601.2b–c: the host must tie the count to the announced X of this spell or ability.
        if (exactX && (!phrase.ExactX || !AnnouncesComparisonX(phrase))) return null;
        var count = maximum is null ? ReadCount(prefix)
            : prefix switch { UpToX => (0, int.MaxValue, false), "up to X other " => (0, int.MaxValue, true), _ => null };
        // Only one creature can be attacking alone (CR 506.5), so those words count no plural.
        if (count is not { } terms || terms.Max > 1 && body.EndsWith(AttackingAlone, StringComparison.Ordinal)) return null;
        var opponents = terms.Max > 1 && body.EndsWith(YourOpponents, StringComparison.Ordinal);
        if (opponents) body = body[..^YourOpponents.Length] + AnOpponent;
        var singular = terms.Max > 1 ? ReadPlural(body) : body;
        var filter = singular is null ? null : ReadFilter(singular);
        if (filter is null) return null;
        var rendered = WriteFilter(filter);
        if ((terms.Max > 1 ? WritePlural(rendered) : rendered) != body) return null;
        Selector selector = Selector.Permanents(filter);
        if (comparison is { } bound)
        {
            if (exactX || maximum is not null || !AnnouncesComparisonX(phrase)) return null;
            selector = new AnnouncedXSelector(selector, bound);
        }
        var spec = new TargetSpec(selector, terms.Min, terms.Max, new TargetRules(terms.Other))
        {
            Description = label,
            MaximumQuantity = maximum,
        };
        return exactX ? spec.ExactlyX() : spec;
    }

    private static bool AnnouncesComparisonX(Phrase phrase)
    {
        if (phrase.AnnouncesTargetComparisonX || phrase.Card is null) return true;
        var card = phrase.Card;
        if (!(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) || !SpellLineFamily.AnnouncesX(card))
            return false;
        // CR 601.2b, 601.2f: this reader can bind the price only after the optional cost has a typed cast route.
        return AdditionalCostSentence.Find(card.OracleText) is not { } clause || !AdditionalCostSentence.IsOptional(clause);
    }

    /// <summary>A single permanent's mana value compared with the announced X (CR 601.2b–c, 608.2b).</summary>
    internal static TargetSpec? ReadPermanentWithAnnouncedManaValue(Phrase phrase, IGrammar grammar)
    {
        if (phrase.Card is { } card && card.ManaCost?.Contains("{X}", StringComparison.Ordinal) != true
            || AnnouncedXComparison.Read(phrase.Text) is not { Measure: XMeasuredBy.ManaValue, Strict: false, AtLeast: not true } comparison
            || !phrase.Text.EndsWith(comparison.Wording, StringComparison.Ordinal)) return null;
        var basis = phrase with { Text = phrase.Text[..^comparison.Wording.Length] };
        return grammar.Read<TargetSpec>(NodeKind.Filter, basis) is { Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield } } spec
            ? spec with { Filter = new AnnouncedXSelector(spec.Filter, comparison), Description = phrase.Text }
            : null;
    }

    // The target phrase without the words that say what X is.
    internal static string TargetWords(string description) =>
        description.IndexOf(WhereX, StringComparison.Ordinal) is >= 0 and var binding ? description[..binding] : description;

    // "Target creatures your opponents control" and "... an opponent controls" are one filter (CR 102.2, 109.5), printed two
    // ways: the words a spec was read from say which.
    private const string YourOpponents = " " + ControllerPhrase.OpposingPlural;
    private const string AttackingAlone = " that's attacking alone";
    private const string AnOpponent = " " + ControllerPhrase.Opposing;

    private static TargetSpec? PlayerTarget(string text) => text switch
    {
        "target player" => TargetSpec.Player(),
        "any number of target players" => TargetSpec.AnyNumberOfPlayers,
        "up to one target player" => TargetSpec.UpToOnePlayer(),
        "target opponent" => TargetSpec.Opponent(),
        "target player or planeswalker" => TargetSpec.PlayerOrPlaneswalker(),
        "target opponent or planeswalker" => TargetSpec.OpponentOrPlaneswalker(),
        _ => null,
    };

    private static (int Min, int Max, bool Other)? ReadCount(string prefix)
    {
        if (prefix == "") return (1, 1, false);
        if (prefix is ExactX or "X other ") return (0, int.MaxValue, prefix != ExactX);
        if (prefix == "another ") return (1, 1, true);
        var other = prefix.EndsWith(" other ", StringComparison.Ordinal);
        var count = other ? prefix[..^" other ".Length] : prefix.TrimEnd();
        if (count == "any number of") return (0, int.MaxValue, other);
        if (count == "one or more") return (1, int.MaxValue, other);
        if (count == "one or two") return (1, 2, other);
        if (count == "one, two, or three") return (1, 3, other);
        var optional = count.StartsWith("up to ", StringComparison.Ordinal);
        var n = NumberOf(optional ? count["up to ".Length..] : count);
        return n > (optional ? 0 : 1) ? (optional ? 0 : n, n, other) : null;
    }

    private static string CountText(TargetSpec spec)
    {
        var other = spec.Rules.NotItsSource || spec.Rules.DistinctFromRequest.HasValue;
        if (spec is { Min: 1, Max: 1 }) return other ? "another " : "";
        var count = spec switch
        {
            { CountIsX: true } => "X",
            { MaximumQuantity: not null } => "up to X",
            { Min: 0, Max: int.MaxValue } => "any number of",
            { Min: 1, Max: int.MaxValue } => "one or more",
            { Min: 0 } when NumberWord(spec.Max) is { } n => $"up to {n}",
            { Min: 1, Max: 2 } => "one or two",
            { Min: 1, Max: 3 } => "one, two, or three",
            _ when spec.Min == spec.Max && NumberWord(spec.Max) is { } n => n,
            _ => throw new InvalidOperationException("The count has no printed wording."),
        };
        return other ? $"{count} other " : $"{count} ";
    }

    // "Up to seven target attacking creatures": the counts of target slots go past the ones other instructions print.
    private static readonly string[] MoreNumbers = ["six", "seven", "eight", "nine", "ten"];

    private static int NumberOf(string word) =>
        Array.IndexOf(MoreNumbers, word) is >= 0 and var more ? 6 + more : LineText.NumberOf(word);

    internal static string? NumberWord(int n) =>
        n >= 6 && n - 6 < MoreNumbers.Length ? MoreNumbers[n - 6] : LineText.NumberWord(n);

    private const string AndOr = " and/or ";

    // The noun of a counted slot is plural, and only the head noun: "artifact creatures", "creature tokens". "A and/or B" of
    // two nouns is one slot that takes either (CR 115.1).
    private static string? ReadPlural(string body)
    {
        var join = body.IndexOf(AndOr, StringComparison.Ordinal);
        if (join < 0) return ReadHead(body);
        var left = body[..join];
        var last = left.LastIndexOf(' ') + 1;
        return SingularNoun(left[last..]) is { } first && ReadHead(body[(join + AndOr.Length)..]) is { } second
            ? $"{left[..last]}{first} or {second}" : null;
    }

    private static string? ReadHead(string body)
    {
        var words = body.Split(' ');
        for (var i = 0; i < words.Length; i++)
        {
            if (SingularNoun(words[i]) is not { } noun) continue;
            words[i] = noun;
            return string.Join(' ', words);
        }
        return null;
    }

    private static string? SingularNoun(string word) => word switch
    {
        "creatures" or "permanents" or "artifacts" or "enchantments" or "lands" or "planeswalkers" or "tokens" => word[..^1],
        _ => AffectedGroupFamily.SubtypeByPlural(word) is { } type ? SubtypeWord(type) : null,
    };

    private static bool IsNounWord(string word) =>
        word is "creature" or "permanent" or "artifact" or "enchantment" or "land" or "planeswalker" or "token"
        || char.IsUpper(word.FirstOrDefault()) && Term(word) is ObjectFilter.HasCardSubtype;

    private static string PluralNoun(string word) =>
        Term(word) is ObjectFilter.HasCardSubtype { Subtype: var type } ? AffectedGroupFamily.Plural(type) : word + "s";

    // The head is the last noun of the first run of nouns. A second run of one noun after "or" is the other half of an
    // "and/or"; a shared head ("Goblin or Orc creatures") stays "or".
    private static string WritePlural(string body)
    {
        var words = body.Split(' ').ToList();
        var first = words.FindIndex(IsNounWord);
        if (first < 0) return body;
        var head = first;
        while (head + 1 < words.Count && IsNounWord(words[head + 1])) head++;
        if (head + 2 < words.Count && words[head + 1] == "or" && IsNounWord(words[head + 2]))
        {
            var other = head + 2;
            while (other + 1 < words.Count && IsNounWord(words[other + 1])) other++;
            if (head == first && other == head + 2)
            {
                words[head + 1] = "and/or";
                words[head] = PluralNoun(words[head]);
            }
            words[other] = PluralNoun(words[other]);
        }
        else words[head] = PluralNoun(words[head]);
        return string.Join(' ', words);
    }

    public string Render(TargetSpec node, IRenderer renderer) => Print(node);

    /// <summary>Derive a generated definition's prompt label from its typed target terms.</summary>
    internal static TargetSpec Describe(TargetSpec node) => node with { Description = Print(node) };

    /// <summary><see cref="Describe"/> for a slot printed "... your opponents control".</summary>
    internal static TargetSpec DescribeOpponents(TargetSpec node) =>
        Describe(node with { Description = YourOpponents });

    internal static string Print(TargetSpec node)
    {
        if (node.HasConflictingExactCount)
            throw new InvalidOperationException("An exact X target cannot have another count.");
        if (node.Rules.NotTheEventObject)
        {
            var label = node.Description.EndsWith(TargetRules.OtherThanThatCreature, StringComparison.Ordinal)
                ? node.Description[..^TargetRules.OtherThanThatCreature.Length] : node.Description;
            return Print(node with { Rules = node.Rules with { NotTheEventObject = false }, Description = label })
                + TargetRules.OtherThanThatCreature;
        }
        if (node.Filter is AnnouncedXSelector bounded)
        {
            if (bounded.Basis is ZoneSelector { Zone: Zones.ZoneType.Graveyard })
                return GraveyardTargetPhrase.Print(node)
                    ?? throw new InvalidOperationException("The graveyard target has no supported printed wording.");
            var suffix = bounded.Comparison.Wording;
            var label = node.Description.EndsWith(suffix, StringComparison.Ordinal)
                ? node.Description[..^suffix.Length] : node.Description;
            // A battlefield restriction like "nonland" already implies a permanent to the selector.
            var basis = bounded.Basis is ZoneSelector zone && IsNegation(zone.Filter)
                ? zone with { Filter = zone.Filter & ObjectFilter.Any } : bounded.Basis;
            return Print(node with { Filter = basis, Description = label }) + suffix;
        }
        if (PlayerTarget(node.Description) is { } player && node == player) return node.Description;
        // The surrounding instruction prints the relationship. Each target slot has its own prompt label (CR 601.2c).
        if (node.Rules.ControlledByRequest is int controller && node == TargetSpec.Creature().ControlledByPickOf(controller)
            || node.Rules.DistinctFromRequest is int earlier && node.Max is > 1 and <= 5
                && node == SeparateTargetDamageRow.OtherDamageTargets(node.Max, earlier)
            || node == TargetSpec.AnyNumberOfCreaturesOrPlaneswalkers
            || node == TargetSpec.LandThatPlayerControls
            || node == TargetSpec.EnchantmentThatPlayerControls)
            return node.Description;
        if (node.Filter is not ZoneSelector { Zone: Zones.ZoneType.Battlefield } selector
            || node.Rules.ControlledByRequest is not null)
            throw new InvalidOperationException("Expected a battlefield target with its own selector.");
        var body = WriteFilter(selector.Filter);
        // A tree with status moved inside an alternative must not print the
        // same words as a tree with status shared across the whole list.
        if (ReadFilter(body) != selector.Filter)
            throw new InvalidOperationException("The target filter has no unambiguous printed wording.");
        if (node.Max > 1 && body.EndsWith(AttackingAlone, StringComparison.Ordinal))
            throw new InvalidOperationException("Only one creature can be attacking alone (CR 506.5).");
        var noun = node.Max > 1 ? WritePlural(body) : body;
        if (node.Max > 1 && noun.EndsWith(AnOpponent, StringComparison.Ordinal)
            && TargetWords(node.Description).EndsWith(YourOpponents, StringComparison.Ordinal))
            noun = noun[..^AnOpponent.Length] + YourOpponents;
        var count = node.MaximumQuantity;
        var binding = count is null || count == QuantityDef.AnnouncedX ? ""
            : WhereX + (CountQuantityFamily.CountedWords(count)
                ?? throw new InvalidOperationException("The target ceiling has no printed count."));
        return $"{CountText(node)}target {noun}{binding}";
    }

    // In the noun, "or" joins
    // alternatives in the same slot ("red or green creature", "attacking or blocking creature").
    private static readonly (string Text, ObjectFilter Filter)[] Suffixes =
    [
        (" with a +1/+1 counter on it", ObjectFilter.HasCounters(CounterType.PlusOnePlusOne)),
        (" with a counter on it", ObjectFilter.HasCounters()),
        (" without flying", !ObjectFilter.HasKeyword("flying")),
        (" with flying", ObjectFilter.HasKeyword("flying")),
        (" other than enchanted creature", !ObjectFilter.AttachedHost),
        (" with toxic", ObjectFilter.HasKeyword("toxic")),
        (" that's attacking alone", new ObjectFilter.IsAttackingAlone()),
        (" " + EntryHistoryPhrase.ShortRelativeClause, EntryHistoryPhrase.Short),
        (" " + EntryHistoryPhrase.LongRelativeClause, EntryHistoryPhrase.Long),
        (" blocking this creature", new ObjectFilter.BlocksSource()),
        (" " + ControllerPhrase.Different, ObjectFilter.OpponentControls),
        (" " + ControllerPhrase.Yours, ObjectFilter.YouControl),
        (AnOpponent, ObjectFilter.AnOpponentControls),
        // CR 108.3. The owner, whoever controls it.
        (" you own", ObjectFilter.OwnedByYou),
    ];

    internal static readonly ObjectFilter Colorless = !(ObjectFilter.Is(ManaColor.White) | ObjectFilter.Is(ManaColor.Blue)
        | ObjectFilter.Is(ManaColor.Black) | ObjectFilter.Is(ManaColor.Red) | ObjectFilter.Is(ManaColor.Green));

    private static ObjectFilter? ReadFilter(string text)
    {
        foreach (var (suffix, filter) in Suffixes)
            if (text.EndsWith(suffix, StringComparison.Ordinal))
                return WithRider(text[..^suffix.Length], filter);
        // CR 208.1: one number for both, and either one satisfies it.
        var size = Regex.Match(text, @"^(.+) with power or toughness (\d+) or (greater|less)$");
        if (size.Success && int.TryParse(size.Groups[2].Value, out var both))
            return WithRider(size.Groups[1].Value, new ObjectFilter.PowerCompared(both, size.Groups[3].Value == "greater")
                | new ObjectFilter.ToughnessCompared(both, size.Groups[3].Value == "greater"));
        var power = Regex.Match(text, @"^(.+) with power (\d+) or (greater|less)$");
        if (power.Success && int.TryParse(power.Groups[2].Value, out var n))
            return WithRider(power.Groups[1].Value, new ObjectFilter.PowerCompared(n, power.Groups[3].Value == "greater"));
        var toughness = Regex.Match(text, @"^(.+) with toughness (\d+) or (greater|less)$");
        if (toughness.Success && int.TryParse(toughness.Groups[2].Value, out var t))
            return WithRider(toughness.Groups[1].Value, new ObjectFilter.ToughnessCompared(t, toughness.Groups[3].Value == "greater"));
        var value = Regex.Match(text, @"^(.+) with mana value (\d+)( or greater| or less)?$");
        if (value.Success && int.TryParse(value.Groups[2].Value, out var mv))
            return WithRider(value.Groups[1].Value, new ObjectFilter.PermanentManaValue(mv,
                value.Groups[3].Value switch { " or greater" => true, " or less" => false, _ => null }));

        if (text.StartsWith("nonattacking, nonblocking ", StringComparison.Ordinal))
            return !text.Contains(" or ", StringComparison.Ordinal) && ReadFilter(text["nonattacking, nonblocking ".Length..]) is { } idle
                ? ((!ObjectFilter.Attacking) & !new ObjectFilter.Blocking()) & idle : null;

        if (ReadNounList(text) is { } listed) return listed;
        var words = text.Split(' ');
        var join = Array.IndexOf(words, "or");
        if (join >= 0 && ReadIndependentBranches(words, join) is { } independent) return independent;
        if (join >= 0
            && words.Take(join).Any(word => IsStatus(Term(word.TrimEnd(',')))))
            return IsStatus(Term(words[0].TrimEnd(','))) ? ReadStatusUnion(text) : null;
        if (!words.Any(word => IsNoun(Term(word)))) return null;
        if (words.Any(word => Term(word) is ObjectFilter.Not { A: ObjectFilter.HasCardSubtype })
            && !words.Any(word => Term(word) is ObjectFilter.HasCardType or ObjectFilter.AnyObject)) return null;
        return ReadTerms(words);
    }

    // A controller after two complete noun phrases qualifies both (CR 102.2, 109.5: "an opponent controls" too), and so does
    // a mana value after "creature or planeswalker". A trailing characteristic can qualify just the final noun
    // ("artifact or creature with flying"). Leave that wording unread until its scope has a proof.
    private static ObjectFilter? WithRider(string text, ObjectFilter rider)
    {
        var noun = ReadFilter(text);
        if (noun is null || !IsController(rider) && HasAlternativeNouns(noun)
            && !(rider is ObjectFilter.PermanentManaValue
                && (noun == CreatureOrPlaneswalker || noun is ObjectFilter.And(var group, var controller)
                    && IsController(controller) && TypeAlternatives(group)))) return null;
        return noun & rider;
    }

    private static bool IsController(ObjectFilter rider) =>
        rider == ObjectFilter.YouControl || rider == ObjectFilter.OpponentControls
        || rider == ObjectFilter.AnOpponentControls || rider == ObjectFilter.OwnedByYou;

    private static readonly ObjectFilter CreatureOrPlaneswalker =
        ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Planeswalker);

    // With a controller between the type list and the mana value, both qualifiers apply to the whole list.
    private static bool TypeAlternatives(ObjectFilter filter) => filter is ObjectFilter.HasCardType
        || filter is ObjectFilter.Or(var left, ObjectFilter.HasCardType) && TypeAlternatives(left);

    private static bool HasAlternativeNouns(ObjectFilter term) => term switch
    {
        ObjectFilter.And(var left, var right) => HasAlternativeNouns(left) || HasAlternativeNouns(right),
        ObjectFilter.Or(var first, _) => IsNoun(first) || first is ObjectFilter.And || HasAlternativeNouns(first),
        _ => false,
    };

    // Independent alternatives have a complete noun on each side and an explicit
    // modifier on the right: "artifact or non-Aura enchantment", "Saga or enchantment
    // creature". Two creature subtypes instead share their trailing noun.
    private static ObjectFilter? ReadIndependentBranches(string[] words, int join)
    {
        if (join == 0 || words.Length != join + 3 || !IsNoun(Term(words[join - 1]))
            || Term(words[^1]) is not ObjectFilter.HasCardType || Term(words[^2]) is not { } modifier) return null;
        if (modifier is not (ObjectFilter.HasCardType or ObjectFilter.HasColor or ObjectFilter.HasCardSupertype
            or ObjectFilter.Not { A: ObjectFilter.HasCardSubtype }) && !IsStatus(modifier)) return null;
        if (IsStatus(modifier) && (join < 2 || words[join - 1] != words[^1])) return null;
        return ReadTerms(words[..join]) is { } left && ReadTerms(words[(join + 1)..]) is { } right ? left | right : null;
    }

    // "Goblin, Orc, or Pirate", "artifact, enchantment, or land": three or more creature subtypes, or card types, in one
    // slot, and no other noun.
    private static ObjectFilter? ReadNounList(string text)
    {
        if (!text.Contains(", or ", StringComparison.Ordinal)) return null;
        var names = Regex.Split(text, ", or |, ");
        if (names is [.., "nonbasic land"] && names.Length > 2
            && names[..^1].Select(Term).All(term => term is ObjectFilter.HasCardType))
            return names[..^1].Select(name => Term(name)!).Append(!ObjectFilter.Is(CardSupertype.Basic) & ObjectFilter.Is(CardType.Land))
                .Aggregate(Union);
        var terms = names.Select(Term).ToArray();
        return names.Length >= 3 && (terms.All(IsCreatureSubtype) || terms.All(term => term is ObjectFilter.HasCardType))
            ? terms.Select(term => term!).Aggregate(Union) : null;
    }

    // A leading status shares scope over a list of creature subtypes. A list
    // of statuses shares the trailing noun. Independently modified creature
    // branches each repeat "creature". Other mixed nouns leave scope unclear.
    private static ObjectFilter? ReadStatusUnion(string text)
    {
        var parts = Regex.Split(text, ", or |, | or ");
        var first = parts[0].Split(' ');
        var last = parts[^1].Split(' ');
        if (last.Length > 1 && parts.SkipLast(1).All(part => IsStatus(Term(part))) && IsStatus(Term(last[0]))
            && ReadFilter(string.Join(' ', last.Skip(1))) is { } noun)
            return parts.SkipLast(1).Select(part => Term(part)!).Append(Term(last[0])!).Aggregate(Union) & noun;

        if (first.Length != 2 || Term(first[0]) is not { } status || !IsCreatureSubtype(Term(first[1]))) return null;
        var names = parts.Skip(1).ToArray();
        var hasCreature = last is [_, "creature"];
        if (hasCreature) names[^1] = last[0];
        if (!names.All(name => IsCreatureSubtype(Term(name)))) return null;
        var shared = status & names.Prepend(first[1]).Select(name => Term(name)!).Aggregate(Union);
        return hasCreature ? shared & ObjectFilter.Is(CardType.Creature) : shared;
    }

    private static ObjectFilter Union(ObjectFilter left, ObjectFilter right) => left | right;

    private static bool IsCreatureSubtype(ObjectFilter? term) =>
        term is ObjectFilter.HasCardSubtype subtype && CreatureTypes.IsCreatureType(subtype.Subtype);

    private static bool IsStatus(ObjectFilter? term) => term is ObjectFilter.IsAttackingNow or ObjectFilter.Blocking
        or ObjectFilter.IsBlockedNow or ObjectFilter.IsUnblockedNow or ObjectFilter.IsTappedNow or ObjectFilter.Not { A: ObjectFilter.IsTappedNow or ObjectFilter.IsAttackingNow or ObjectFilter.Blocking }
        || Equals(term, ObjectFilter.Enchanted);

    private static bool IsNoun(ObjectFilter? term) => term is ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype
        or ObjectFilter.IsAToken or ObjectFilter.AnyObject or ObjectFilter.IsCommander;

    private static bool SharesSlot(ObjectFilter first, ObjectFilter next) => IsNoun(first) && IsNoun(next)
        || IsStatus(first) && IsStatus(next)
        || (first is ObjectFilter.HasColor || first.Equals(Colorless)) && (next is ObjectFilter.HasColor || next.Equals(Colorless));

    private static bool CanModifyNounList(ObjectFilter.Or nouns, ObjectFilter? prefix, bool last)
    {
        if (IsCreatureSubtype(nouns.A) && IsCreatureSubtype(nouns.B)) return true;
        return last && nouns is { A: ObjectFilter.HasCardType, B: ObjectFilter.HasCardType }
            && prefix is ObjectFilter.Or { A: ObjectFilter.HasColor, B: ObjectFilter.HasColor };
    }

    private static ObjectFilter? ReadTerms(string[] words)
    {
        ObjectFilter? result = null;
        for (var i = 0; i < words.Length; i++)
        {
            // "nonartifact, nonblack creature": a comma stands between two negations, and nowhere else.
            var word = words[i];
            if (word.EndsWith(',') && i + 1 < words.Length && Negated(words[i + 1].TrimEnd(',')) is not null)
                word = word[..^1];
            else if (Negated(word) is not null && i + 1 < words.Length && Negated(words[i + 1].TrimEnd(',')) is not null)
                return null;
            if (Term(word) is not { } group) return null;
            var first = group;
            while (i + 2 < words.Length && words[i + 1] == "or")
            {
                if (Term(words[i + 2]) is not { } alternative || !SharesSlot(first, alternative)) return null;
                group |= alternative;
                i += 2;
            }
            // A modifier on just one side of dissimilar nouns leaves scope open
            // ("legendary creature or Vehicle"). Creature subtypes share modifiers.
            // Two parallel lists ("black or green creature or planeswalker") share both slots.
            if (group is ObjectFilter.Or nouns && IsNoun(first) && (result is not null || i + 1 < words.Length)
                && !CanModifyNounList(nouns, result, i + 1 == words.Length))
                return null;
            result = result is null ? group : result & group;
        }
        return result;
    }

    private static ObjectFilter? Term(string word)
    {
        if (word == "attacking") return ObjectFilter.Attacking;
        if (word == "blocking") return new ObjectFilter.Blocking();
        if (word == "blocked") return ObjectFilter.Blocked;
        if (word == "unblocked") return ObjectFilter.Unblocked;
        if (word == "nonattacking") return !ObjectFilter.Attacking;
        if (word == "nonblocking") return !new ObjectFilter.Blocking();
        if (word == "tapped") return ObjectFilter.Tapped;
        if (word == "untapped") return !ObjectFilter.Tapped;
        if (word == "enchanted") return ObjectFilter.Enchanted;
        if (word == "suspected") return ObjectFilter.Suspected;
        if (word == "commander") return new ObjectFilter.IsCommander();
        if (word == "token") return ObjectFilter.Token;
        if (word == "permanent") return ObjectFilter.Any;
        if (HistoricNoun.Read(word) is { } historic) return historic;
        if (word == "colorless") return Colorless;
        if (word == "multicolored") return ObjectFilter.Multicolored;
        if (word == "monocolored") return ObjectFilter.Monocolored;
        if (Negated(word) is { } not) return not;
        if (word is "white" or "blue" or "black" or "red" or "green")
            return ObjectFilter.Is(Enum.Parse<ManaColor>(word, true));
        if (word is "legendary" or "snow") return ObjectFilter.Is(Enum.Parse<CardSupertype>(word, true));
        if (word is "artifact" or "creature" or "planeswalker" or "land" or "enchantment")
            return ObjectFilter.Is(Enum.Parse<CardType>(word, true));
        var pt = word.Split('/');
        if (pt.Length == 2 && int.TryParse(pt[0], out var p) && int.TryParse(pt[1], out var t))
            return new ObjectFilter.ExactPt(p, t);
        bool negative = word.StartsWith("non-", StringComparison.Ordinal);
        var name = negative ? word[4..] : word;
        if (name.Length == 0 || !char.IsUpper(name[0])
            || !Enum.TryParse<CardSubtype>(name.Replace("-", ""), out var subtype)
            || name != SubtypeWord(subtype)) return null;
        return negative ? !ObjectFilter.Is(subtype) : ObjectFilter.Is(subtype);
    }

    // "Nonland", "nonblack", "nontoken", "nonlegendary" (CR 105.2, 205): the joined prefix; a subtype takes "non-".
    private static ObjectFilter? Negated(string word) => word switch
    {
        "nonartifact" or "noncreature" or "nonenchantment" or "nonland" =>
            !ObjectFilter.Is(Enum.Parse<CardType>(word[3..], true)),
        "nonwhite" or "nonblue" or "nonblack" or "nonred" or "nongreen" =>
            !ObjectFilter.Is(Enum.Parse<ManaColor>(word[3..], true)),
        "nonlegendary" => !ObjectFilter.Is(CardSupertype.Legendary),
        "nonbasic" => !ObjectFilter.Is(CardSupertype.Basic),
        "nontoken" => !ObjectFilter.Token,
        _ => null,
    };

    private static bool IsNegation(ObjectFilter term) => term is ObjectFilter.Not
    {
        A: ObjectFilter.HasCardType or ObjectFilter.HasColor or ObjectFilter.HasCardSupertype or ObjectFilter.IsAToken,
    };

    private static string SubtypeWord(CardSubtype subtype) => subtype == CardSubtype.AssemblyWorker ? "Assembly-Worker" : subtype.ToString();

    private static string WriteFilter(ObjectFilter filter)
    {
        if (filter.Equals(Colorless)) return "colorless";
        if (filter is ObjectFilter.And and)
        {
            if (and.A is ObjectFilter.And(ObjectFilter.Not { A: ObjectFilter.IsAttackingNow }, ObjectFilter.Not { A: ObjectFilter.Blocking }))
                return $"nonattacking, nonblocking {WriteFilter(and.B)}";
            foreach (var (suffix, term) in Suffixes)
                if (and.B.Equals(term)) return WriteFilter(and.A) + suffix;
            if (and.B is ObjectFilter.Or(ObjectFilter.PowerCompared strong, ObjectFilter.ToughnessCompared wide)
                && strong.Value == wide.Value && strong.AtLeast == wide.AtLeast)
                return $"{WriteFilter(and.A)} with power or toughness {strong.Value} or {(strong.AtLeast ? "greater" : "less")}";
            if (and.B is ObjectFilter.PowerCompared power)
                return $"{WriteFilter(and.A)} with power {power.Value} or {(power.AtLeast ? "greater" : "less")}";
            if (and.B is ObjectFilter.ToughnessCompared tough)
                return $"{WriteFilter(and.A)} with toughness {tough.Value} or {(tough.AtLeast ? "greater" : "less")}";
            if (and.B is ObjectFilter.PermanentManaValue mana)
                return $"{WriteFilter(and.A)} with mana value {mana.Value}"
                    + (mana.AtLeast switch { true => " or greater", false => " or less", null => "" });
            var between = IsNegation(and.B) && IsNegation(and.A is ObjectFilter.And(_, var before) ? before : and.A) ? ", " : " ";
            return WriteFilter(and.A) + between + WriteFilter(and.B);
        }
        return filter switch
        {
            ObjectFilter.Or or => WriteUnion(or),
            ObjectFilter.HasCardType type => type.Type.ToString().ToLowerInvariant(),
            ObjectFilter.IsHistoricObject => HistoricNoun.Word,
            ObjectFilter.HasCardSupertype type => type.Supertype.ToString().ToLowerInvariant(),
            ObjectFilter.HasCardSubtype type => SubtypeWord(type.Subtype),
            ObjectFilter.Not { A: ObjectFilter.HasCardSubtype sub } => "non-" + WriteFilter(sub),
            ObjectFilter.HasColor color => color.Color.ToString().ToLowerInvariant(),
            ObjectFilter.ColorsCounted count => count.Several ? "multicolored" : "monocolored",
            ObjectFilter.Not { A: ObjectFilter.HasCardType or ObjectFilter.HasColor or ObjectFilter.HasCardSupertype
                or ObjectFilter.IsAToken } not => "non" + WriteFilter(not.A),
            ObjectFilter.ExactPt pt => $"{pt.Power}/{pt.Toughness}",
            ObjectFilter.IsAttackingNow => "attacking",
            ObjectFilter.IsSuspected => "suspected",
            ObjectFilter.Blocking => "blocking",
            ObjectFilter.IsBlockedNow => "blocked",
            ObjectFilter.IsUnblockedNow => "unblocked",
            ObjectFilter.Not { A: ObjectFilter.IsAttackingNow } => "nonattacking",
            ObjectFilter.Not { A: ObjectFilter.Blocking } => "nonblocking",
            ObjectFilter.IsTappedNow => "tapped",
            ObjectFilter.Not { A: ObjectFilter.IsTappedNow } => "untapped",
            ObjectFilter.WithAttached a when a.Equals(ObjectFilter.Enchanted) => "enchanted",
            ObjectFilter.IsCommander => "commander",
            ObjectFilter.IsAToken => "token",
            ObjectFilter.AnyObject => "permanent",
            _ => throw new InvalidOperationException($"No target wording for {filter}."),
        };
    }

    private static string WriteUnion(ObjectFilter.Or union)
    {
        var terms = new List<string> { WriteFilter(union.B) };
        var left = union.A;
        while (left is ObjectFilter.Or preceding)
        {
            terms.Add(WriteFilter(preceding.B));
            left = preceding.A;
        }
        terms.Add(WriteFilter(left));
        terms.Reverse();
        return terms.Count == 2 ? string.Join(" or ", terms) : string.Join(", ", terms.Take(terms.Count - 1)) + ", or " + terms[^1];
    }
}
