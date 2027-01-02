using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A batch of creature tokens with identical printed characteristics (CR 111.2, 111.3, 701.7a). The tokens
/// can be any colour, can have a second card type, and get their printed subtypes and keywords. The number can be
/// fixed, announced with the spell or ability (CR 107.3), or counted at resolution (CR 608.2h).</summary>
public sealed partial class CreatureTokenEffectFamily : INodeFamily<EffectDef.CreateCreatureTokens>
{
    internal const string EachPlayerCreates = "each player creates ";
    internal const string YouCreate = "you create ";
    internal const string ItsControllerCreates = "its controller creates ";
    private const string BlockingWords = "This token can't block";
    internal const string CannotBlock = " with \"" + BlockingWords + ".\"";
    private const string BlockingQuote = BlockingWords + ",";
    private const string WhereX = " where X is ";
    private const string CreaturesInYourGraveyard = "the number of creature cards in your graveyard";
    private const string Tapped = "tapped ";
    private static readonly QuantityDef GraveyardCreatureCount = new QuantityDef.InView(
        CountNoun.Read("creature cards in your graveyard", plural: true, asItResolves: true)!);

    internal static bool IsDeathCount(QuantityDef count) =>
        count is QuantityDef.SourcePower or QuantityDef.SourceCounters { XWording: true }
        || count is QuantityDef.InView && count == GraveyardCreatureCount;

    private const string ManaSpentSize = ", where X is the amount of mana spent to cast that spell";

    internal static bool MayBindSize(string text) => text.Contains(ManaSpentSize, StringComparison.Ordinal);

    private const string PerCounter = " for each ";
    private const string ForEachOpponent = "for each opponent";
    private const string OpponentAttacked = "opponent you attacked this turn";
    private const string AttackHistoryPrefix = "for each " + OpponentAttacked + ", ";
    private const string TappedAndAttacking = "tapped and attacking ";
    private const string SingularAttacking = " that's tapped and attacking";
    private const string PluralAttacking = " that are tapped and attacking";
    private const string NamedAttacking = " enters tapped and attacking";
    private const string ForEachOpponentPrefix = ForEachOpponent + ", ";
    private const string ForEachOpponentSuffix = " " + ForEachOpponent;
    private const string YouHave = " you have";

    internal static bool MayCountOpponents(ReadOnlySpan<char> text) =>
        text.StartsWith(ForEachOpponentPrefix, StringComparison.Ordinal)
        || text.StartsWith("For each opponent, ", StringComparison.Ordinal)
        || text.EndsWith(ForEachOpponentSuffix, StringComparison.Ordinal)
        || text.EndsWith(ForEachOpponentSuffix + YouHave, StringComparison.Ordinal);

    internal static bool MayCountAttackHistory(ReadOnlySpan<char> text) =>
        text.StartsWith(AttackHistoryPrefix, StringComparison.Ordinal)
        || text.StartsWith("For each " + OpponentAttacked + ", ", StringComparison.Ordinal);

    private const string Color = "(?:white|blue|black|red|green)";

    [GeneratedRegex(@"\A[Cc]reate (?:(?<name>" + NamePattern + @"), a legendary|(?<count>a|an|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|that many|X)) (?<attacking>tapped and attacking )?(?<tapped>tapped )?(?:(?<variable>X/X)|(?<power>0|[1-9][0-9]*)/(?<toughness>0|[1-9][0-9]*)) (?<colors>colorless|" + Color + @"(?:(?:, and |, | and )" + Color + @")*) (?<subtypes>[A-Z][A-Za-z'-]*(?: [A-Z][A-Za-z'-]*)*) (?:(?<type>artifact|enchantment|land) )?creature token(?<plural>s)?(?: with (?<keywords>[a-z][a-z0-9, ]*))?(?: named (?<aftername>" + NamePattern + @"))?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    private const string NamePattern = @"[A-Z][A-Za-z0-9'’. -]*(?:, [A-Za-z0-9'’. -]+)*";
    private const string ItGainsHaste = ". It gains haste until end of turn";
    private const string ThatTokenGainsHaste = ". That token gains haste until end of turn";
    private const string TheyGainHaste = ". They gain haste";
    private const string UntilEndOfTurn = " until end of turn";

    [GeneratedRegex(@"\A" + NamePattern + @"\z", RegexOptions.CultureInvariant)]
    private static partial Regex PrintedName();

    private static readonly string[] Counts = ["a", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    // CR 702: each works on a token from the list of keywords it is created with. A keyword with a number or a cost does not.
    private static readonly FrozenSet<string> TokenKeywords = new[]
    {
        "Flying", "Reach", "Vigilance", "Trample", "Haste", "First strike", "Double strike", "Deathtouch", "Lifelink", "Forestwalk",
        "Menace", "Hexproof", "Indestructible", "Defender", "Prowess", "Changeling",
    }.ToFrozenSet(StringComparer.Ordinal);

    public string Id => "effect.create-creature-token";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.CreateCreatureTokens);

    public FamilyInfo Info { get; } = new()
    {
        Item = "Majik-Gaming/majik#6546",
        Rules = ["CR 111.2", "CR 111.3", "CR 508.4", "CR 614.16", "CR 701.7a"],
        // The enclosing whole-line family's games prove the effect and its entry conditions together.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.CreateCreatureTokens? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        var label = TokenBatchCount.ReadLabel(ref text, phrase);
        var creator = TokenCreator.Implicit;
        if (QuantityDef.TriggeringEventAmount.IsDamage(phrase.EventAmount)
            && text.StartsWith(YouCreate, StringComparison.Ordinal))
        {
            creator = TokenCreator.You;
            text = text["you ".Length..];
        }
        else if (phrase.Referent == Referent.TriggeringPermanent && QuantityDef.TriggeringEventAmount.IsDamage(phrase.EventAmount)
            && text.StartsWith(ItsControllerCreates + "that many ", StringComparison.Ordinal))
        {
            creator = TokenCreator.ItsController;
            text = "create " + text[ItsControllerCreates.Length..];
        }
        var historical = MayCountAttackHistory(text);
        if (historical)
        {
            var creation = text.AsSpan(AttackHistoryPrefix.Length);
            var entryAt = creation.StartsWith("create a " + TappedAndAttacking, StringComparison.Ordinal) ? "create a ".Length
                : creation.StartsWith("create an " + TappedAndAttacking, StringComparison.Ordinal) ? "create an ".Length : 0;
            if (entryAt == 0) return null;
            text = string.Concat(creation[..entryAt], creation[(entryAt + TappedAndAttacking.Length)..]);
        }
        var creates = text.StartsWith("create ", StringComparison.Ordinal)
            || text.StartsWith("Create ", StringComparison.Ordinal);
        var opponents = ReadOpponentWording(ref text, creates);
        if (!creates && opponents is null && !TokenBatchCount.Starts(text)) return null;
        var attach = AttachSourceRow.ReadTokenMove(ref text, phrase, grammar);
        var fate = TokenFateWords.Read(ref text);
        var haste = ReadGrantedHaste(ref text);
        var deathCount = TokenBatchCount.Starts(text) ? ReadDeathCount(ref text, phrase) : null;
        var slot = deathCount is null ? TokenBatchCount.Read(ref text, phrase, grammar) : null;
        var batchCount = deathCount ?? slot?.Count;
        if (slot is { ExplicitYou: true }) creator = TokenCreator.You;
        var attackWording = ReadAttackingSuffix(ref text, out var namedEntrant, out var pluralAttack);
        var variable = phrase.HasExactCast && text.EndsWith(ManaSpentSize, StringComparison.Ordinal);
        if (variable) text = text[..^ManaSpentSize.Length];

        // CR 111.3: the words in quotes are an ability the token is created with.
        var split = QuotedAbility.TrySplit(text, out var head, out var join, out var quoted);
        var body = split ? head : text;
        QuantityDef.SourceCounters? sourceCount = null;
        var suffix = body.IndexOf(PerCounter, StringComparison.Ordinal);
        if (suffix >= 0)
        {
            if (opponents is not null || split || !phrase.AsStep || ReadSourceCount(body[(suffix + PerCounter.Length)..], phrase) is not { } counted)
                return null;
            sourceCount = counted;
            body = body[..suffix];
        }
        var match = Printed().Match(body);
        // "with flying and", or "with" alone when no keyword is printed.
        if (!match.Success || split && join is "with" or "and"
            && match.Groups["keywords"].Success != (join == "and")) return null;
        var legendaryName = match.Groups["name"] is { Success: true } named ? named.Value : null;
        var afterName = match.Groups["aftername"] is { Success: true } stated ? stated.Value : null;
        var name = legendaryName ?? afterName;
        var number = match.Groups["count"].Value;
        var eventCount = number == "that many";
        var tapped = match.Groups["tapped"].Success;
        var attackingPrefix = match.Groups["attacking"].Success;
        if (attackWording is not null && (attackingPrefix || historical || tapped)
            || namedEntrant is not null && namedEntrant != legendaryName
            || attackWording == TokenAttackWording.AfterToken && pluralAttack != match.Groups["plural"].Success
            || legendaryName is not null && afterName is not null) return null;
        var captured = eventCount && QuantityDef.TriggeringEventAmount.CanRead(phrase.EventAmount);
        var countedEach = TokenBatchCount.PrintedMultiplier(batchCount, slot?.Wording);
        if ((number == "X") != (batchCount is not null && countedEach is null) || tapped && batchCount is null && !eventCount
            || (batchCount is not null || eventCount) && opponents is not null) return null;
        if (eventCount && !captured && phrase.EventAmount != TriggerAmountKind.CombatDamage) return null;
        if (afterName is not null && batchCount is null && number is not ("a" or "an")) return null;
        var count = legendaryName is not null || number == "an" ? 1 : Array.IndexOf(Counts, number) + 1;
        var power = 0;
        var toughness = 0;
        var announcedSize = batchCount is QuantityDef.X && match.Groups["variable"].Success;
        var land = match.Groups["type"].ValueSpan.SequenceEqual("land");
        var artifact = match.Groups["type"].ValueSpan.SequenceEqual("artifact");
        if ((variable || announcedSize) != match.Groups["variable"].Success
            || sourceCount is not null && (count != 1 || batchCount is not null)
            || countedEach is not null && countedEach != count
            || (batchCount is not null && countedEach is null || eventCount || count > 1) != match.Groups["plural"].Success
            || !(variable || announcedSize) && (!int.TryParse(match.Groups["power"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out power)
                || !int.TryParse(match.Groups["toughness"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out toughness))
            || legendaryName is null && count == 1 && number != (variable ? "an" : attackingPrefix || tapped ? "a" : Article(power))
            || Colors(match.Groups["colors"].Value) is not { } colors
            || Subtypes(match.Groups["subtypes"].Value, land, artifact) is not { } subtypes) return null;

        Seq<string> keywords = default;
        AbilityDef.Keyword? numbered = null;
        if (match.Groups["keywords"] is { Success: true } printed)
        {
            const string toxic = "toxic ";
            if ((split || phrase.IsTokenListItem) && printed.ValueSpan.StartsWith(toxic, StringComparison.Ordinal)
                && ToxicFamily.TryValue(printed.ValueSpan[toxic.Length..], out var value))
                numbered = new AbilityDef.Keyword(ToxicFamily.Keyword) { Value = value };
            else
            {
                if (Keywords(printed.Value, phrase, grammar, deathCount is not null) is not { } read) return null;
                keywords = read;
            }
        }

        Seq<FrameDef> abilities = default;
        var cannotBlock = split && batchCount is not null && slot?.Wording is null
            && quoted == (batchCount is QuantityDef.X ? BlockingWords + "." : BlockingQuote);
        if (split && !cannotBlock)
        {
            var placement = join switch
            {
                "with" => TokenQuoteJoin.With,
                "and" => TokenQuoteJoin.And,
                "It has" => TokenQuoteJoin.ItHas,
                _ => TokenQuoteJoin.TheyHave,
            };
            var plural = match.Groups["plural"].Success;
            if (placement == TokenQuoteJoin.ItHas && plural || placement == TokenQuoteJoin.TheyHave && !plural) return null;
            // The earlier two-level token definitions keep their C# representation.
            var frame = placement is TokenQuoteJoin.With or TokenQuoteJoin.And && colors.Count == 1 && name is null
                && QuotedAbility.Read(quoted, subtypes) is { } old && IsTokenAbility(old) ? old
                : QuotedAbility.ReadPermanent(quoted, subtypes, name,
                    match.Groups["type"] is { Success: true } typeWord
                        ? Enum.Parse<CardType>(typeWord.Value, ignoreCase: true) : null,
                    legendaryName is not null, placement);
            if (frame is null) return null;
            abilities = Seq.Of(frame);
        }

        if (historical && (count != 1 || opponents is not null || sourceCount is not null)) return null;
        var history = historical ? grammar.Read<QuantityDef>(NodeKind.Quantity,
            new Phrase("the number of opponents you attacked this turn", phrase.Card)) : null;
        if (historical && history is not QuantityDef.OpponentsAttackedThisTurn) return null;
        QuantityDef quantity = history ?? (opponents is not null ? CountForOpponents(count)
            : sourceCount is { } measured ? measured
            : batchCount ?? (captured ? new QuantityDef.TriggeringEventAmount(phrase.EventAmount)
                : eventCount ? new QuantityDef.TriggeringCombatDamage() : QuantityDef.Of(count)));
        var token = new EffectDef.CreateCreatureTokens(quantity, power, toughness, colors, subtypes, keywords)
        {
            Abilities = abilities,
            Creator = creator,
            NumberedKeyword = numbered,
            BodySize = variable ? new QuantityDef.TriggeringCastManaSpent() : announcedSize ? QuantityDef.AnnouncedX : null,
            Fate = fate,
            Named = name,
            Legendary = legendaryName is not null,
            OpponentWording = opponents,
            CountWording = slot?.Wording,
            CountLabel = label,
            TappedAndAttacking = historical || attackingPrefix || attackWording is not null,
            AttackWording = attackWording,
            EntersTapped = tapped,
            CannotBlock = cannotBlock,
            GrantedHaste = haste,
            Attachment = attach,
            ExtraTypes = match.Groups["type"] is { Success: true } type
                ? Seq.Of(Enum.Parse<CardType>(type.Value, ignoreCase: true))
                : default,
        };
        return CanWrite(token) && (phrase.ReadsWinningFlipToken || !IsOneAttackingToken(token)) ? token : null;
    }

    private static CreatedTokenHaste? ReadGrantedHaste(ref string text)
    {
        if (text.EndsWith(ItGainsHaste, StringComparison.Ordinal))
        {
            text = text[..^ItGainsHaste.Length];
            return new(CreatedTokenHasteReference.It, UntilEndOfTurn: true);
        }
        if (text.EndsWith(ThatTokenGainsHaste, StringComparison.Ordinal))
        {
            text = text[..^ThatTokenGainsHaste.Length];
            return new(CreatedTokenHasteReference.ThatToken, UntilEndOfTurn: true);
        }
        var temporary = (TheyGainHaste + UntilEndOfTurn).Length;
        if (text.EndsWith(TheyGainHaste + UntilEndOfTurn, StringComparison.Ordinal))
        {
            text = text[..^temporary];
            return new(CreatedTokenHasteReference.They, UntilEndOfTurn: true);
        }
        if (!text.EndsWith(TheyGainHaste, StringComparison.Ordinal)) return null;
        text = text[..^TheyGainHaste.Length];
        return new(CreatedTokenHasteReference.They, UntilEndOfTurn: false);
    }

    private static TokenAttackWording? ReadAttackingSuffix(ref string text, out string? entrant, out bool plural)
    {
        entrant = null;
        plural = text.EndsWith(PluralAttacking, StringComparison.Ordinal);
        if (plural || text.EndsWith(SingularAttacking, StringComparison.Ordinal))
        {
            text = text[..^(plural ? PluralAttacking.Length : SingularAttacking.Length)];
            return TokenAttackWording.AfterToken;
        }
        if (!text.EndsWith(NamedAttacking, StringComparison.Ordinal)) return null;
        var split = text.LastIndexOf(". ", StringComparison.Ordinal);
        if (split < 0) return null;
        entrant = text[(split + ". ".Length)..^NamedAttacking.Length];
        text = text[..split];
        return TokenAttackWording.NamedEntrantSentence;
    }

    // CR 603.10a, 608.2h: power belongs to the departed incarnation. The graveyard count is current at resolution.
    private static QuantityDef? ReadDeathCount(ref string text, Phrase phrase)
    {
        if (phrase.Referent != Referent.DepartedSource) return null;
        var at = text.LastIndexOf(WhereX, StringComparison.Ordinal);
        if (at < 2) return null;
        var separator = text[at - 1];
        if (separator != ',' && (separator != '"' || text[at - 2] != ',')) return null;
        var words = text[(at + WhereX.Length)..];
        var count = ReadDeathQuantity(words, phrase);
        if (count is not null) text = text[..(separator == ',' ? at - 1 : at)];
        return count;
    }

    private static QuantityDef? ReadDeathQuantity(string words, Phrase phrase)
    {
        if (words == CreaturesInYourGraveyard) return GraveyardCreatureCount;
        const string numberOf = "the number of ";
        if (words.StartsWith(numberOf, StringComparison.Ordinal))
            return ReadSourceCount(words[numberOf.Length..], phrase, plural: true) is { } counters
                ? counters with { XWording = true } : null;
        if (words == "its power") return QuantityDef.SourcePower.Its;
        if (!words.EndsWith(QuantityDef.SourcePower.Possessive, StringComparison.Ordinal)) return null;
        var self = words[..^QuantityDef.SourcePower.Possessive.Length];
        return SelfReference.IsWholeReference(self, phrase.Card) ? new QuantityDef.SourcePower(self) : null;
    }

    private static QuantityDef CountForOpponents(int count) => count == 1
        ? new QuantityDef.Opponents() : new QuantityDef.Scaled(new QuantityDef.Opponents(), count);

    private static OpponentTokenWording? ReadOpponentWording(ref string text, bool creates)
    {
        if (!creates && (text.StartsWith(ForEachOpponentPrefix, StringComparison.Ordinal)
            || text.StartsWith("For each opponent, ", StringComparison.Ordinal)))
        {
            var body = text[ForEachOpponentPrefix.Length..];
            if (body.StartsWith("you create ", StringComparison.Ordinal))
            {
                text = body[4..];
                return OpponentTokenWording.BeforeYouCreate;
            }
            if (body.StartsWith("create ", StringComparison.Ordinal))
            {
                text = body;
                return OpponentTokenWording.BeforeCreation;
            }
        }
        else if (creates && text.EndsWith(ForEachOpponentSuffix + YouHave, StringComparison.Ordinal))
        {
            text = text[..^(ForEachOpponentSuffix.Length + YouHave.Length)];
            return OpponentTokenWording.AfterCreationYouHave;
        }
        else if (creates && text.EndsWith(ForEachOpponentSuffix, StringComparison.Ordinal))
        {
            text = text[..^ForEachOpponentSuffix.Length];
            return OpponentTokenWording.AfterCreation;
        }
        return null;
    }

    private static QuantityDef.SourceCounters? ReadSourceCount(string words, Phrase phrase, bool plural = false)
    {
        var counterOn = plural ? " counters on " : " counter on ";
        var split = words.IndexOf(counterOn, StringComparison.Ordinal);
        if (split <= 0 || CounterWords.Of(words[..split]) is not { } marker
            || marker.Kind != CounterWordKind.Marker && (!plural || marker.Counter != CounterType.PlusOnePlusOne))
            return null;
        var source = words[(split + counterOn.Length)..];
        if (source == "it" ? phrase.Referent is not (Referent.Source or Referent.DepartedSource)
            : !SelfReference.IsWholeReference(source, phrase.Card))
            return null;
        return new(marker.Counter, source);
    }

    private static string Article(int power) => power is 8 or 11 or 18 ? "an" : "a";

    // "white", "white and blue", "white, blue, and black".
    private static string Listed(IReadOnlyList<string> words) => words.Count switch
    {
        1 => words[0],
        2 => $"{words[0]} and {words[1]}",
        _ => $"{string.Join(", ", words.Take(words.Count - 1))}, and {words[^1]}",
    };

    private static string ColorWords(Seq<ManaColor> colors) =>
        colors.Count == 0 ? "colorless" : Listed([.. colors.Select(color => SliceInfo.Lower(color.ToString()))]);

    private static string[] Words(string list) => list.Split([", and ", ", ", " and "], StringSplitOptions.None);

    // CR 105.2b, 105.2c. The list must print back exactly, so a repeated colour or another punctuation is not read.
    private static Seq<ManaColor>? Colors(string words)
    {
        if (words == "colorless") return Seq<ManaColor>.Empty;
        var colors = Seq.Of([.. Words(words).Select(word => Enum.Parse<ManaColor>(word, ignoreCase: true))]);
        return colors.Distinct().Count() == colors.Count && ColorWords(colors) == words ? colors : null;
    }

    private static Seq<string>? Keywords(string printed, Phrase phrase, IGrammar grammar, bool deathCount)
    {
        var words = Words(printed);
        var names = new string[words.Length];
        for (var i = 0; i < words.Length; i++)
        {
            var name = SliceInfo.Sentence(words[i]);
            if (deathCount && name == "Islandwalk" && Array.IndexOf(names, name) < 0)
            {
                names[i] = name;
                continue;
            }
            if (!TokenKeywords.Contains(name) || Array.IndexOf(names, name) >= 0) return null;
            // Prowess and changeling are no keywords an effect gives, so the granted-keyword reader does not have them.
            if (name is not ("Prowess" or "Changeling")
                && grammar.Read<AbilityDef.Keyword>(NodeKind.Keyword, new Phrase(words[i], phrase.Card))?.Name != name) return null;
            names[i] = name;
        }

        return Listed(words) == printed ? Seq.Of(names) : null;
    }

    // Each name is one creature type that prints back, so "Time Lord" is never read as two (CR 205.3m).
    private static Seq<CardSubtype>? Subtypes(string words, bool land, bool artifact)
    {
        var read = new List<CardSubtype>(3);
        foreach (var word in words.Replace("Time Lord", nameof(CardSubtype.TimeLord), StringComparison.Ordinal).Split(' '))
        {
            if (CreatureTypes.ToSubtype(word) is not { } subtype
                && (!Enum.TryParse(word, out subtype)
                    || !(land && LandSubtypes.All.Contains(subtype) || artifact && ArtifactSubtypes.All.Contains(subtype))))
                return null;
            read.Add(subtype);
        }

        return string.Join(' ', read.Select(SubtypeNames.Printed)) == words ? Seq.Of([.. read]) : null;
    }

    internal static bool IsFixedSingle(EffectDef.CreateCreatureTokens node) =>
        node.Count is QuantityDef.Fixed { Value: 1 } && IsFixedWithOptionalFlying(node);

    internal static bool IsFixedRepeatToken(EffectDef.CreateCreatureTokens node) =>
        node is { Count: QuantityDef.Fixed { Value: 1 }, Subtypes.Count: 1, ExtraTypes.Count: 0,
            Abilities.Count: 0, Keywords.Count: 0, Colors.Count: 1 or 2, Attachment: null }
        && IsOrdinary(node) && HasWritableCharacteristics(node);

    /// <summary>A fixed token of one colour and one subtype with no ability in quotes: what the games of the older token
    /// readers prove.</summary>
    internal static bool IsFixedWithOptionalFlying(EffectDef.CreateCreatureTokens node) =>
        node is { Count: QuantityDef.Fixed { Value: 1 or 2 }, EachPlayer: false, TappedAndAttacking: false, Attachment: null,
            Subtypes.Count: 1, Keywords: [] or ["Flying"], Abilities.Count: 0 }
        && IsOneColorToken(node);

    /// <summary>The one ability in quotes a token can be written with: "{cost}: This token gets +P/+T until end of turn."
    /// (CR 602.1, 514.2).</summary>
    internal static bool IsTokenActivation(FrameDef frame) => frame is ActivatedAbilityDef activated
        && PumpUntilEndOfTurnFamily.Activation.Of(activated) is { Limited: false, Self: { } self }
        && string.Equals(self, "this token", StringComparison.OrdinalIgnoreCase);

    /// <summary>The abilities a token can be written with: its fixed self-pump activation, or "When this token dies, create
    /// [a token]." whose token has at most that activation (CR 603.6c, 700.4), so a quote is at most two levels deep.</summary>
    internal static bool IsTokenAbility(FrameDef frame) => IsTokenActivation(frame) || frame is TriggeredAbilityDef
    {
        When: TriggerDef.DiesSelf { PrintedReference: { } self },
        Effect: EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed { Value: 1 } } made,
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0,
    } && string.Equals(self, "this token", StringComparison.OrdinalIgnoreCase)
        && (made.Abilities.Count == 0 || IsTokenActivation(made.Abilities[0])) && IsOneColorToken(made);

    internal static bool IsFixedReachSpider(EffectDef.CreateCreatureTokens node) => node is
    {
        Count: QuantityDef.Fixed { Value: 1 }, Power: 1, Toughness: 2, Colors: [ManaColor.Green],
        Subtypes: [CardSubtype.Spider], Keywords: ["Reach"], Abilities.Count: 0, ExtraTypes.Count: 0,
    } && IsOrdinary(node);

    /// <summary>The token the older token readers and their games know: one colour, one or two one-word subtypes, no other card type,
    /// flying or defender at most (or the reach of a Spider and of a token for each attacker), and at most four.</summary>
    internal static bool IsOneColorToken(EffectDef.CreateCreatureTokens node) =>
        node is { EachPlayer: false, CannotBlock: false, Colors.Count: 1, ExtraTypes.Count: 0,
            Subtypes.Count: 1 or 2, NumberedKeyword: null } && HasWritableCharacteristics(node)
        && IsOrdinary(node)
        // A type printed with a space, a hyphen or an apostrophe is not part of it.
        && node.Subtypes.All(subtype => SubtypeNames.Printed(subtype) == subtype.ToString())
        && (IsFixedReachSpider(node) || node is
        { Count: QuantityDef.Fixed { Value: >= 1 and <= 4 }, Keywords: [] or ["Flying"] or ["Defender"] }
        or { Count: QuantityDef.CreaturesAttackingYou, Keywords: ["Reach"], Abilities.Count: 0 })
        && (node.Abilities.Count == 0 || IsTokenAbility(node.Abilities[0]));

    /// <summary>The token any trigger may create: <see cref="IsOneColorToken"/>, at most two of them. A wider one needs a
    /// partition whose games play it.</summary>
    internal static bool IsTriggeredToken(EffectDef.CreateCreatureTokens node) =>
        node.Count is not QuantityDef.Fixed { Value: > 2 } && IsOneColorToken(node);

    private static bool HasWritableCharacteristics(EffectDef.CreateCreatureTokens node, bool deathCount = false) =>
        node is { Subtypes.Count: >= 1 and <= 3 }
        && (node is { BodySize: null, Power: >= 0, Toughness: >= 0 } && (node.Toughness > 0 || node.Legendary)
            || node is { BodySize: QuantityDef.TriggeringCastManaSpent, Power: 0, Toughness: 0,
                Count: QuantityDef.Fixed { Value: 1 }, Fate: not null }
            || node is { BodySize: QuantityDef.X, Count: QuantityDef.X, Power: 0, Toughness: 0 })
        && node.Colors.All(color => color is ManaColor.White or ManaColor.Blue or ManaColor.Black or ManaColor.Red or ManaColor.Green)
        && node.Colors.Distinct().Count() == node.Colors.Count
        && node.ExtraTypes is [] or [CardType.Artifact] or [CardType.Enchantment] or [CardType.Land]
        && (node.ExtraTypes is [CardType.Land]
            ? node.Count is QuantityDef.X && node.Subtypes.Any(CreatureTypes.IsCreatureType)
                && node.Subtypes.All(subtype => LandSubtypes.All.Contains(subtype) || CreatureTypes.IsCreatureType(subtype))
            : node.Subtypes.All(subtype => CreatureTypes.IsCreatureType(subtype)
                || node.ExtraTypes is [CardType.Artifact] && ArtifactSubtypes.All.Contains(subtype)))
        && node.Subtypes.Distinct().Count() == node.Subtypes.Count
        && node.Keywords.All(deathCount ? IsDeathTokenKeyword : TokenKeywords.Contains)
        && node.Keywords.Distinct().Count() == node.Keywords.Count;

    private static bool IsDeathTokenKeyword(string keyword) => TokenKeywords.Contains(keyword) || keyword == "Islandwalk";

    internal static bool IsTargetPlayerBatch(EffectDef.CreateCreatureTokens node) => node is
    {
        Creator: TokenCreator.Implicit, Count: QuantityDef.Fixed { Value: 1 }, Keywords.Count: > 0,
        Abilities.Count: 0, EachPlayer: false, EntersTapped: false, CannotBlock: false, MayByTriggeringController: false,
        OpponentWording: null, CountWording: null, CountLabel: null, Attachment: null, NumberedKeyword: null,
    } && IsOrdinary(node) && HasWritableCharacteristics(node);

    // An ability in quotes is written only on the older shape, whose games play it.
    internal static bool CanWrite(EffectDef.CreateCreatureTokens node)
    {
        if (node.TargetCreator is { } target)
            return target is { Slot: >= 0, Distributive: false, JoinedSource: null, NoEach: false } && IsTargetPlayerBatch(node);
        if (!TokenBatchCount.CanWriteLabel(node.Count, node.CountLabel)) return false;
        if (node.Count is QuantityDef.Scaled
            { Inner: QuantityDef.ControlledByNamedPlayer { Who: QuantityDef.CountedPlayer.They } }) return false;
        if (node.CountWording is { } placement)
            return TokenBatchCount.CanWrite(node.Count, placement)
                // The existing opponent-count haste recipe has its own entry implementation.
                && (placement != CountedTokenWording.EqualTo || node.Count is not QuantityDef.Opponents
                    || !node.Keywords.Contains("Haste"))
                && node is { EachPlayer: false, OpponentWording: null, BodySize: null, Creator: not TokenCreator.ItsController,
                    Attachment: null, GrantedHaste: null, Legendary: false, Abilities.Count: 0,
                    MayByTriggeringController: false, CannotBlock: false, NumberedKeyword: null }
                && (node is { TappedAndAttacking: false, AttackWording: null } || IsCountedAttackingBatch(node))
                && node.Named is null
                && CanWriteFate(node) && HasWritableCharacteristics(node);
        if (node.Creator != TokenCreator.Implicit && (node.EachPlayer || node.OpponentMultiplier is not null
            || node.Count is not (QuantityDef.Fixed or QuantityDef.TriggeringEventAmount)
            || node.Creator == TokenCreator.ItsController && (node.Count is not QuantityDef.TriggeringEventAmount
                || node.TappedAndAttacking || node.Attachment is not null || node.Fate is not null || node.GrantedHaste is not null)))
            return false;
        if (node.AttackWording is not null && !node.TappedAndAttacking) return false;
        if (node.Attachment is not null && (!IsOrdinary(node) || node is not
            { Count: QuantityDef.Fixed { Value: 1 }, EachPlayer: false, OpponentWording: null, Abilities.Count: 0,
                Attachment: { PrintedSource: "this Equipment", Bearer: Affected.CreatedToken } })) return false;
        if (node.NumberedKeyword is not null && node is not
            { Abilities: [] or [QuotedAbilityDef], Keywords: [], NumberedKeyword: { Name: ToxicFamily.Keyword, Value: > 0 } })
            return false;
        if (node.Abilities is [QuotedAbilityDef quote])
            return quote.CanBind && !node.CannotBlock && !node.EachPlayer && !node.EntersTapped && node.OpponentWording is null
                && (node.Count is QuantityDef.Fixed { Value: >= 1 and <= 10 } or QuantityDef.TriggeringCombatDamage
                    || TokenBatchCount.IsVariableCreation(node))
                && (node.Named is null || IsStatedName(node.Named))
                && (!node.Legendary || node.Named is not null && node.Count is QuantityDef.Fixed { Value: 1 })
                && (quote.Join is not (TokenQuoteJoin.With or TokenQuoteJoin.And)
                    || (quote.Join == TokenQuoteJoin.And) == (node.Keywords.Count > 0 || node.NumberedKeyword is not null))
                && (quote.Join != TokenQuoteJoin.ItHas || node.Count is QuantityDef.Fixed { Value: 1 })
                && (quote.Join != TokenQuoteJoin.TheyHave || node.Count is not QuantityDef.Fixed { Value: 1 })
                && CanWriteFate(node) && HasWritableCharacteristics(node);
        if (node is { Count: QuantityDef.SourcePower { PrintedReference: "this creature" },
            Fate: { Action: TokenFateAction.Exile, Timing: TokenFateTiming.NextEndStep, Reference: TokenFateReference.Them } })
            return node.Named is null && node is { Legendary: false, EachPlayer: false, OpponentWording: null,
                    Creator: TokenCreator.Implicit, Abilities.Count: 0, BodySize: null, GrantedHaste: null,
                    TappedAndAttacking: false, EntersTapped: false, CannotBlock: false, Attachment: null,
                    CountLabel: null, NumberedKeyword: null }
                && HasWritableCharacteristics(node);
        if (IsDeathCount(node.Count))
            return IsOrdinary(node) && node is { EachPlayer: false, OpponentWording: null, Abilities.Count: 0 }
                && (node.Count is not QuantityDef.SourceCounters counters
                    || CounterWords.Of(counters.Counter) is { Kind: CounterWordKind.Marker }
                    || counters.Counter == CounterType.PlusOnePlusOne)
                && HasWritableCharacteristics(node, deathCount: true);
        if (TokenBatchCount.IsVariableCreation(node))
            return (node.Named is null || node.Count is (QuantityDef.TriggeringCastManaSpent { SaysCastIt: true } or QuantityDef.LifeGainedThisTurn)
                    && IsStatedName(node.Named))
                && node is { Legendary: false, GrantedHaste: null, Abilities.Count: 0 }
                && CanWriteFate(node) && HasWritableCharacteristics(node);
        if (node.Count is QuantityDef.TriggeringEventAmount || node is { EntersTapped: true, Count: QuantityDef.TriggeringCombatDamage })
            return IsOrdinary(node) && node is { EachPlayer: false, OpponentWording: null, Abilities.Count: 0, CannotBlock: false }
                && HasWritableCharacteristics(node);
        if (node.EntersTapped) return false;
        if (node.Count is QuantityDef.OpponentsAttackedThisTurn) return IsAttackHistoryBatch(node);
        if (IsOneAttackingToken(node)) return HasWritableCharacteristics(node);
        if (node.TappedAndAttacking && (node.Fate is null || node.Count is not QuantityDef.Fixed
            || node.AttackWording == TokenAttackWording.NamedEntrantSentence && (!node.Legendary || node.Named is null)
            || node.Legendary && node.AttackWording is null)) return false;
        if (node.OpponentMultiplier is not null || node.OpponentWording is not null) return IsOpponentBatch(node);
        if (node.EachPlayer) return IsEachPlayersBatch(node);
        if (node.Named is { } name)
        {
            if (node.Count is not QuantityDef.Fixed { Value: 1 } || !IsStatedName(name)
                || !node.Legendary && node is not { Fate: not null, AttackWording: TokenAttackWording.AfterToken })
                return false;
        }
        else if (node.Legendary) return false;
        if (node.GrantedHaste is { } haste && (haste.Reference == CreatedTokenHasteReference.They
                ? node.Count is not QuantityDef.Fixed { Value: > 1 }
                : !haste.UntilEndOfTurn || node.Count is not QuantityDef.Fixed { Value: 1 })) return false;
        return !node.CannotBlock && CanWriteFate(node) && (IsOneColorToken(node)
            || (node.Count is QuantityDef.Fixed { Value: >= 1 and <= 12 } or QuantityDef.TriggeringCombatDamage
                || node.Count is QuantityDef.SourceCounters counted && CounterWords.Of(counted.Counter) is { Kind: CounterWordKind.Marker })
            && node.Abilities.Count == 0 && HasWritableCharacteristics(node));
    }

    // CR 508.4, 608.2h: entrants attack, but this count is read once from the resolving controller's graveyard.
    internal static bool IsCountedAttackingBatch(EffectDef.CreateCreatureTokens node) => node is
    {
        Count: QuantityDef.Scaled { Multiplier: 1, Inner: QuantityDef.InView count },
        CountWording: CountedTokenWording.ForEachAfter, TappedAndAttacking: true, EntersTapped: false,
        AttackWording: TokenAttackWording.AfterToken, Fate: null, CountLabel: null,
    } && count == GraveyardCreatureCount || CountsNonFaerieAttackers(node);

    internal static bool CountsNonFaerieAttackers(EffectDef.CreateCreatureTokens node) => node is
    {
        Count: QuantityDef.Scaled { Multiplier: 1, Inner: QuantityDef.InView count },
        CountWording: CountedTokenWording.ForEachBefore, TappedAndAttacking: true, EntersTapped: false,
        AttackWording: null, Fate: null, CountLabel: null,
    } && count.Expression == CountNoun.CurrentNonFaerieAttackers;

    internal static bool IsOneAttackingToken(EffectDef.CreateCreatureTokens node) => node is
    {
        Count: QuantityDef.Fixed { Value: 1 }, TappedAndAttacking: true, AttackWording: TokenAttackWording.AfterToken,
        CountLabel: null, CountWording: null, EntersTapped: false,
        EachPlayer: false, CannotBlock: false, Abilities: [], BodySize: null, Fate: null,
        GrantedHaste: null, Legendary: false, Attachment: null, NumberedKeyword: null,
        OpponentMultiplier: null, OpponentWording: null, Creator: TokenCreator.Implicit,
    } && node.Named is null;

    internal static bool IsAttackHistoryBatch(EffectDef.CreateCreatureTokens node) => node is
    {
        Count: QuantityDef.OpponentsAttackedThisTurn, TappedAndAttacking: true, OpponentWording: null,
        EachPlayer: false, CannotBlock: false, Abilities.Count: 0, BodySize: null,
        Fate: null, GrantedHaste: null, Legendary: false,
    } && node.Named is null && HasWritableCharacteristics(node);

    internal static bool IsOpponentBatch(EffectDef.CreateCreatureTokens node) =>
        node is
        {
            OpponentMultiplier: >= 1 and <= 10 and var count,
            OpponentWording: OpponentTokenWording.BeforeCreation or OpponentTokenWording.BeforeYouCreate
                or OpponentTokenWording.AfterCreation or OpponentTokenWording.AfterCreationYouHave,
            EachPlayer: false, TappedAndAttacking: false, CannotBlock: false, Abilities.Count: 0, BodySize: null,
            Fate: null, GrantedHaste: null,
        } && HasWritableCharacteristics(node)
        && (node.Named is { } name ? node.Legendary && count == 1 && IsStatedName(name) : !node.Legendary);

    private static bool IsOrdinary(EffectDef.CreateCreatureTokens node) =>
        node.Named is null && node is { Legendary: false, TappedAndAttacking: false, GrantedHaste: null, BodySize: null, Fate: null };

    internal static bool IsStatedName(string name) => name.Trim() == name && PrintedName().IsMatch(name);

    private static bool CanWriteFate(EffectDef.CreateCreatureTokens node) => node.Fate is null
        || node.Fate.MatchesNumber(node.Count is QuantityDef.Fixed { Value: 1 } or QuantityDef.SourceCounters { XWording: false });

    internal static bool IsEachPlayersBatch(EffectDef.CreateCreatureTokens node) =>
        node is { EachPlayer: true, Count: QuantityDef.Fixed { Value: 1 or 2 }, Colors.Count: 1, Subtypes.Count: 1,
            Keywords: [], Abilities.Count: 0, ExtraTypes.Count: 0 } && IsOrdinary(node) && HasWritableCharacteristics(node);

    internal static bool IsOptionalControllerBatch(EffectDef.CreateCreatureTokens token) =>
        token is { Count: QuantityDef.Fixed { Value: 1 }, EachPlayer: false, ExtraTypes.Count: 0,
            NumberedKeyword: null, Abilities.Count: 0, Keywords.Count: 0, Attachment: null }
        && IsOrdinary(token) && CanWrite(token);

    internal const string ControllerMayCreate = "its controller may create ";

    public string Render(EffectDef.CreateCreatureTokens node, IRenderer renderer)
    {
        var deathCount = node.CountWording is null && IsDeathCount(node.Count);
        var xCount = node.CountWording is null && (deathCount || TokenBatchCount.IsVariableCreation(node));
        if (!CanWrite(node) || !xCount && node.CountWording is null && node.OpponentMultiplier is null
            && node.Count is not (QuantityDef.Fixed or QuantityDef.TriggeringCombatDamage or QuantityDef.TriggeringEventAmount
                or QuantityDef.SourceCounters or QuantityDef.OpponentsAttackedThisTurn))
            throw new InvalidOperationException($"{Id} does not write {node}.");
        var printedCount = TokenBatchCount.PrintedMultiplier(node.Count, node.CountWording)
            ?? node.OpponentMultiplier ?? node.Count.Printed;
        var singular = !xCount && node.CountWording != CountedTokenWording.EqualTo && (printedCount == 1
            || node.Count is QuantityDef.SourceCounters or QuantityDef.OpponentsAttackedThisTurn);
        var attackPrefix = node is { TappedAndAttacking: true, AttackWording: null };
        var number = node.CountWording == CountedTokenWording.EqualTo ? "" : xCount ? "X " : node.Legendary ? $"{node.Named}, a legendary "
            : singular ? (node.BodySize is not null ? "an" : attackPrefix || node.EntersTapped ? "a" : Article(node.Power)) + " "
            : printedCount is > 1 ? Counts[printedCount.Value - 1] + " " : "that many ";
        var quantity = deathCount
            ? (node.CannotBlock ? "" : ",") + WhereX + (node.Count.SourceCountWords ?? CreaturesInYourGraveyard)
            : xCount && TokenBatchCount.CountedWords(node.Count) is { } words ? TokenBatchCount.WhereX + words
            : node.Count is QuantityDef.SourceCounters countedEach
                ? $"{PerCounter}{CounterWords.Of(countedEach.Counter)!.Word} counter on {countedEach.PrintedReference}"
                : "";
        var keywords = node.NumberedKeyword is { Value: { } value } numbered
            ? $" with {SliceInfo.Lower(numbered.Name)} {DefinitionLiterals.Number(value)}"
            : node.Keywords.Count == 0 ? "" : " with " + Listed([.. node.Keywords.Select(SliceInfo.Lower)]);
        var ability = node.Abilities switch
        {
            [QuotedAbilityDef quote] => (quote.Join switch
            {
                TokenQuoteJoin.With => " with ",
                TokenQuoteJoin.And => " and ",
                TokenQuoteJoin.ItHas => ". It has ",
                TokenQuoteJoin.TheyHave => ". They have ",
                _ => throw new InvalidOperationException("The token quote has no printed join."),
            }) + $"\"{QuotedAbility.Render(quote)}\"",
            [var frame] => $" {(keywords.Length == 0 ? "with" : "and")} \"{QuotedAbility.Render(frame, node.Subtypes)}\"",
            _ => "",
        };
        var type = node.ExtraTypes.Count == 0 ? "" : SliceInfo.Lower(node.ExtraTypes[0].ToString()) + " ";
        if (node.CannotBlock)
            ability = xCount && node.Count is not QuantityDef.X
                ? $" {(keywords.Length == 0 ? "with" : "and")} \"{BlockingQuote}\"" : CannotBlock;
        var create = node.MayByTriggeringController ? ControllerMayCreate : node.OpponentWording switch
        {
            OpponentTokenWording.BeforeCreation => ForEachOpponentPrefix + "create ",
            OpponentTokenWording.BeforeYouCreate => ForEachOpponentPrefix + "you create ",
            _ when node.TargetCreator is not null => "target player creates ",
            _ when node.Creator == TokenCreator.ItsController => ItsControllerCreates,
            _ when node.Creator == TokenCreator.You => YouCreate,
            _ when node is { Count: QuantityDef.OpponentsAttackedThisTurn, CountWording: null } => AttackHistoryPrefix + "create ",
            _ => node.EachPlayer ? EachPlayerCreates : "create ",
        };
        quantity += node.OpponentWording switch
        {
            OpponentTokenWording.AfterCreation => ForEachOpponentSuffix,
            OpponentTokenWording.AfterCreationYouHave => ForEachOpponentSuffix + YouHave,
            _ => "",
        };
        var body = node.BodySize is null
            ? $"{DefinitionLiterals.Number(node.Power)}/{DefinitionLiterals.Number(node.Toughness)}" : "X/X";
        var haste = node.GrantedHaste?.Reference switch
        {
            CreatedTokenHasteReference.It => ItGainsHaste,
            CreatedTokenHasteReference.ThatToken => ThatTokenGainsHaste,
            CreatedTokenHasteReference.They => TheyGainHaste + (node.GrantedHaste.UntilEndOfTurn ? UntilEndOfTurn : ""),
            _ => "",
        };
        var entry = attackPrefix ? TappedAndAttacking : node.EntersTapped ? Tapped : "";
        var statedName = node.Named is not null && !node.Legendary ? $" named {node.Named}" : "";
        var attack = node.AttackWording switch
        {
            TokenAttackWording.AfterToken => singular ? SingularAttacking : PluralAttacking,
            TokenAttackWording.NamedEntrantSentence => $". {node.Named}{NamedAttacking}",
            _ => "",
        };
        var batch = $"{create}{number}{entry}{body} "
            + $"{ColorWords(node.Colors)} {string.Join(' ', node.Subtypes.Select(SubtypeNames.Printed))} "
            + $"{type}creature token{(singular ? "" : "s")}{keywords}{statedName}{attack}{ability}{quantity}";
        if (node.CountWording is { } placement) batch = TokenBatchCount.Write(batch, node.Count, placement, renderer);
        return TokenBatchCount.WriteLabel(batch, node.CountLabel)
            + (node.BodySize is QuantityDef.TriggeringCastManaSpent ? ManaSpentSize : "") + haste
            + (node.Fate is { } fate ? ". " + fate.Sentence : "")
            + (node.Attachment is { } attach ? AttachSourceRow.RenderTokenMove(attach, renderer) : "");
    }
}
