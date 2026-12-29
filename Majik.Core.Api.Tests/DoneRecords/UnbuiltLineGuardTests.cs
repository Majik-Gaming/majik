using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>
/// A playable card does something with every part of every line it prints (CR 113.1). A line family can claim a line
/// that nothing builds: a card with no definition and no factory is built from its text by the binders, which do not
/// know a family's reading. Checks over every card a game plays, each as a game builds it:
/// <list type="number">
/// <item>every printed activated, triggered, mana and bare keyword line has an ability, and every "only as a sorcery" and
/// "only once each turn" is on an ability (any way of building);</item>
/// <item>on a card built from its text, and on each line a factory leaves to the text, every word is changed (for a word no
/// reader knows, and for another one they do know) and every sentence, clause and narrowing word is taken out: what the game
/// holds changes each time (<see cref="BuiltFingerprint"/>). So a part that is matched and then ignored is seen;</item>
/// <item>a line of a factory or hand-written definition that only a family's citation proves is compared with what the card
/// installs (<see cref="ConstructedLineGuardTests"/>), is played by its family's theory, or is shown here: its effect
/// is seen in a game. A shape with no check fails.</item>
/// </list>
/// What this does not see: a part that is read and carried out wrongly, or a flag that is set and enforced nowhere (the
/// real-game proofs judge that); and a part missing from a line that a factory or a hand-written definition builds in code
/// and a test of the card itself proves, when that test does not assert the part.
/// </summary>
[Trait("Category", "Guard")]
public sealed partial class UnbuiltLineGuardTests(ITestOutputHelper output)
{
    /// <summary>Shrink-only: words of a text-built card that change nothing when changed, and how the card still does
    /// what they say. Nothing is listed for a part that has no effect: such a card is fixed or refused.</summary>
    private static readonly Dictionary<string, string> ReadAnotherWay = new(StringComparer.Ordinal)
    {
        ["Boseiju, Who Endures: an opponent controls (as you control)"] = "the restriction is on the target request: AListedRestrictionIsApplied",
        ["Boseiju, Who Endures: an opponent controls (as you don't control)"] = "as above",
        ["Lavaclaw Reaches: without \"until end of turn\""] = "the quoted pump always ends at cleanup (PtEffects.AnimatedPump, CR 514.2), with the animation that gave it",
        ["Snow-Covered Wastes: without \"{T}: Add {C}.\""] = "the mana ability of a Wastes is given with its name",
        ["Wastes: without \"{T}: Add {C}.\""] = "as above",
        ["Temple of the Dragon Queen: hand (as graveyard)"] = "as below",
        ["Temple of the Dragon Queen: hand (as library)"] = "as below",
        ["Temple of the Dragon Queen: enters (as dies)"] = "as below",
        ["Temple of the Dragon Queen: enters (as attacks)"] = "as below",
        ["Temple of the Dragon Queen: without \"As this land enters, you may reveal a Dragon card from your hand.\""] = "as below",
        ["Temple of the Dragon Queen: without \"As this land enters, choose a color.\""] = "as below",
        ["Temple of the Dragon Queen: without \", choose a color\""] = "as below",
        ["Temple of the Dragon Queen: without \", you may reveal a Dragon card from your hand\""] = "as below",
        ["Temple of the Dragon Queen: without \"from your hand\""] = "as below",
        ["Bone Dragon: without \"other\""] = "the cost never offers the card itself (ExileGraveyardCardsCost's \"another\"): ACardIsNotExiledForItsOwnReturn",
        ["Temple of the Dragon Queen: As"] = "the colour choice is built with the mana line that reads it, and the reveal",
        ["Temple of the Dragon Queen: enters"] = "with the \"enters tapped unless\" sentence that reads it (CR 614.1c)",
        ["Temple of the Dragon Queen: you"] = "as above",
        ["Temple of the Dragon Queen: may"] = "as above",
        ["Temple of the Dragon Queen: reveal"] = "as above",
        ["Temple of the Dragon Queen: a"] = "as above",
        ["Temple of the Dragon Queen: card"] = "as above",
        ["Temple of the Dragon Queen: from"] = "as above",
        ["Temple of the Dragon Queen: your"] = "as above",
        ["Temple of the Dragon Queen: hand"] = "as above",
        ["Temple of the Dragon Queen: choose"] = "as above",
        ["Temple of the Dragon Queen: color"] = "as above",
        ["Boseiju, Who Endures: an"] = "the restriction is on the target request: AListedRestrictionIsApplied",
        ["Boseiju, Who Endures: opponent"] = "as above",
        ["Boseiju, Who Endures: controls"] = "as above",
        ["Lavaclaw Reaches: with"] = "joins the animation to its quoted ability, which is read",
        ["Lavaclaw Reaches: It's"] = "\"It's still a land\": the animation keeps the land type (CR 613.1d)",
    };

    /// <summary>Shrink-only (HandBuiltLines.txt): the lines built in code whose only proof is the card's own game,
    /// which nothing compares part by part. No line joins it: <see cref="TheHandBuiltLines_OnlyShrink"/>.</summary>
    private static readonly Lazy<IReadOnlyList<string>> HandBuiltLines = new(() =>
    {
        using var stream = typeof(UnbuiltLineGuardTests).Assembly.GetManifestResourceStream("HandBuiltLines.txt")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    });

    // "Name: line 2: word" is of "Name: line 2".
    private static string LineOf(string entry) => entry.Split(": ") is [var name, var line, _, ..] ? $"{name}: {line}" : entry;

    /// <summary>Shrink-only: a line of a factory's card with a phrase read from its text (an "Enchant" line, a
    /// "you may") and the rest built by the factory, and the real game that plays the rest.</summary>
    private static readonly Dictionary<string, string> PartlyInCode = new(StringComparer.Ordinal)
    {
        ["Akroma, Angel of Wrath: line 1"] = "CommanderDeckCardsInAGameTests.Akroma_HasEachCombatKeywordOfHerLine",
        ["Animate Dead: line 1"] = "BuildContextCreatureAurasInAGameTests.AnimateDead_ReturnsAnOpponentsCreatureCard_AndItsControllerSacrificesItWhenTheAuraLeaves",
        ["Baneslayer Angel: line 1"] = "CommanderDeckCardsInAGameTests.BaneslayerAngel_HasEachCombatKeywordOfItsLine",
        ["Flusterstorm: line 1"] = "StormInAGameTests.Flusterstorm_AfterTwoSpells_CountersTheBolt_ThroughItsCopies",
        ["Heritage Reclamation: line 4"] = "HeritageReclamationInAGameTests.Rule601_2c_TheExileModeExilesTheTargetCard_AndDraws",
        ["Joraga Treespeaker: line 2"] = "UncalledOverloadAbilityGrantCardsInAGameTests.Joraga_PowerAndToughness_FollowTheLevelBands",
        ["Kor Firewalker: line 2"] = "FactorySpellsInAGameTests.KorFirewalker_ARedSpell_AsksTheController_AndGainsOnlyOnYes",
        ["Mask of Memory: line 1"] = "ChosenAndRandomDiscardsInAGameTests.MaskOfMemory_DrawsTwoOnlyIfAccepted_ThenThePlayerChoosesTheDiscard",
        ["Metallic Rebuke: line 1"] = "CostsPaidWithCardsInAGameTests.MetallicRebuke_Improvise_CountersUnlessTheControllerPays3",
        ["Metallic Rebuke: line 2"] = "CostsPaidWithCardsInAGameTests.MetallicRebuke_Improvise_CountersUnlessTheControllerPays3",
        ["Rest in Peace: line 2"] = "GraveyardFunnelInAGameTests.RestInPeace_ACardDiscardedToHandSize_IsExiled",
        ["Sheltered by Ghosts: line 1"] = "BuildContextWardAndMenaceAurasInAGameTests.ShelteredByGhosts_EnchantsOnlyItsCastersCreature_ExilesAnOpponentsPermanent_AndBoostsIt",
        ["Spellseeker: line 1"] = "PoolWideningCardsInAGameTests.Spellseeker_FindsAnInstantOrSorceryOfManaValueTwoOrLess",
        ["Violent Urge: line 1"] = "TheTargetGets, here",
        ["Violent Urge: line 2"] = "PumpUntilEndOfTurnProofTests.ViolentUrgeChecksDeliriumAsItResolves",
    };

    /// <summary>Shrink-only: a printed activated, triggered or mana line with no ability on the card, and why the card
    /// still does what it says.</summary>
    private static readonly Dictionary<string, string> WithoutAnAbility = new(StringComparer.Ordinal)
    {
        ["Joraga Treespeaker: no mana ability"] = "its mana lines belong to its levels (CR 711.2a), granted when it has them",
    };

    [GeneratedRegex(@" *\([^()]*\)")]
    private static partial Regex Reminder();

    [GeneratedRegex(@"^[A-Z][\w' ]+ — ")]
    private static partial Regex AbilityWord();

    [GeneratedRegex(@"^([A-Z][\w' ]+) — ", RegexOptions.Multiline)]
    private static partial Regex FlavorWord();

    [GeneratedRegex(@"^(?:When|Whenever|At)\b")]
    private static partial Regex Triggered();

    [GeneratedRegex(@"^([^:""]+):\s*(.*)$")]
    private static partial Regex CostColon();

    [GeneratedRegex(@"\{|Sacrifice|Pay|Discard|Remove|Exile|Tap|^Return |^[+−-]?\d+$")]
    private static partial Regex CostWords();

    [GeneratedRegex(@"^(?:Choose a color\. )?Add\b")]
    private static partial Regex AddsMana();

    [GeneratedRegex(@"^(?:Equip|Station|(?:\w+ )?\w*[Cc]ycling|Crew|Level up|Outlast|Unearth|Scavenge|Embalm|Eternalize|Reinforce|Transmute)\b")]
    private static partial Regex ActivatedKeyword();

    private static readonly string[] BareKeywords =
    [
        "Flying", "Vigilance", "Trample", "Haste", "Reach", "Deathtouch", "Lifelink", "Menace", "First strike",
        "Double strike", "Defender", "Flash", "Indestructible", "Hexproof", "Infect", "Wither", "Prowess", "Convoke",
        "Changeling", "Shroud", "Exalted", "Devoid", "Fear", "Intimidate", "Shadow", "Flanking", "Undying", "Persist",
        "Unleash", "Riot", "Melee", "Skulk", "Horsemanship",
    ];

    private static bool IsBareKeywordLine(string line) =>
        line.Split(", ").All(word => BareKeywords.Contains(word, StringComparer.OrdinalIgnoreCase));

    private static bool IsSpell(CardEntity row) =>
        row.TypeLine.Contains("Instant", StringComparison.Ordinal) || row.TypeLine.Contains("Sorcery", StringComparison.Ordinal);

    private static IReadOnlyList<string> PrintedRules(CardEntity row, IReadOnlySet<int>? except = null) => PrintedLines.Of(row)
        .Where(line => line.Number > 0 && except?.Contains(line.Number) != true)
        .Select(line => Reminder().Replace(line.RecordText, "").Trim())
        .Where(line => line.Length > 0).ToList();

    /// <summary>The activated, triggered, mana and keyword lines of a permanent that have no ability.</summary>
    internal static List<string> Uncounted(CardEntity row, ICard card)
    {
        var missing = new List<string>();
        if (IsSpell(row) || card is not Card built) return missing;
        var abilities = built.AbilitiesOfEveryFace.ToList();
        HashSet<int> stationLines = [];
        StationTriggerInstallations.Check(row, built, abilities, null, null, missing, stationLines);
        if (StationActivationInstallations.Open(row, built) is { } station)
        {
            foreach (var number in station.LineNumbers)
            {
                stationLines.Add(number);
                station.Check(number, null, null, missing);
            }
            station.CheckUnmatched(missing);
        }
        var lines = PrintedRules(row, stationLines);
        int activated = 0, triggered = 0, mana = 0;
        foreach (var line in lines)
        {
            var body = AbilityWord().Replace(line, "");
            if (IsBareKeywordLine(body))
            {
                foreach (var word in body.Split(", "))
                    if (!abilities.OfType<KeywordAbility>().Any(k => k.Keyword.Equals(word, StringComparison.OrdinalIgnoreCase)))
                        missing.Add($"keyword {word} has no ability");
            }
            else if (Triggered().IsMatch(body)) triggered++;
            else if (CostColon().Match(body) is { Success: true } m && CostWords().IsMatch(m.Groups[1].Value)
                     && !body.StartsWith("Level", StringComparison.Ordinal))
            {
                if (AddsMana().IsMatch(m.Groups[2].Value) && !int.TryParse(m.Groups[1].Value.Replace('−', '-'), out _)) mana++;
                else activated++;
            }
            else if (ActivatedKeyword().IsMatch(body)) activated++;
        }
        // A keyword's ability is its own type (equip, cycling, loyalty), so the count is of what a player can activate.
        var haveActivated = abilities.Count(a => a.GetType().Name is nameof(ActivatedAbility) or nameof(EquipActivatedAbility)
            or "CyclingAbility" or nameof(LoyaltyAbility) or "ExertAsItAttacksAbility");
        // "Whenever you tap a land for mana" is a mana ability of its own type (CR 605.1b).
        var haveTriggered = abilities.Count(a => a is ITriggeredAbility
            || a.GetType().Name is "TappedForManaAbility" or "ManaAddedAbility" or "TriggeredManaAbility");
        if (haveActivated < activated) missing.Add($"{haveActivated} activated abilities, prints {activated}");
        if (haveTriggered < triggered) missing.Add($"{haveTriggered} triggered abilities, prints {triggered}");
        if (mana > 0 && !abilities.OfType<IManaAbility>().Any()) missing.Add("no mana ability");
        // The other way: an ability no printed line explains is one the card does not have.
        // Counted generously: one line can print two cycling abilities, and exert is offered as an activation.
        var explainsActivated = activated + lines.Sum(l => Math.Max(0, Cycling().Count(l) - 1)) + lines.Count(l => l.Contains("exert", StringComparison.OrdinalIgnoreCase));
        // CR 702.62a: one suspend line supplies both exile triggers.
        var explainsTriggered = lines.Sum(l => TriggerWords().Count(l))
            + 2 * lines.Count(l => l.StartsWith("Suspend ", StringComparison.Ordinal))
            + lines.Count(l => l.StartsWith("Echo ", StringComparison.Ordinal))
            + lines.Sum(l => SagaChapter().Match(l) is { Success: true } chapter ? chapter.Groups[1].Value.Split(", ").Length : 0);
        if (haveActivated > explainsActivated) missing.Add($"{haveActivated} activated abilities, prints only {explainsActivated}");
        if (haveTriggered > explainsTriggered) missing.Add($"{haveTriggered} triggered abilities, prints only {explainsTriggered}");
        return missing;
    }

    // A chapter symbol is a triggered ability for each number on it (CR 715.2b).
    [GeneratedRegex(@"^([IVX]+(?:, [IVX]+)*) —")]
    private static partial Regex SagaChapter();

    [GeneratedRegex(@"cycling\b")]
    private static partial Regex Cycling();

    // Every word that can print a triggered ability: the trigger words (CR 603.1) and the keywords that are triggers.
    [GeneratedRegex(@"\b(?:when|whenever|at the|annihilator|backup|battle cry|bushido|cascade|dethrone|evoke|evolve|exalted|extort|fabricate|flanking|for mirrodin|gift|hideaway|ingest|job select|living weapon|melee|mentor|myriad|offspring|persist|prowess|rampage|renown|soulshift|squad|storm|training|undying|ward|afflict|dies or attacks|enters or dies)\b|\b(?:enters|dies) or (?:attacks|dies)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TriggerWords();

    [GeneratedRegex(@"\{[^}]*\}|[+\-−]?\d+|[A-Za-z][A-Za-z'’-]*")]
    private static partial Regex Word();

    // Phrases a reader rightly takes as part of the whole: "this creature" is the card itself (CR 201.5), a search of a
    // library ends with its shuffle (CR 701.23), and the search of a fetch land has one destination
    // (AFetchLand_PutsTheCardOntoTheBattlefield).
    [GeneratedRegex(@"\b[Tt]his (?:artifact|creature|enchantment|land|Vehicle)\b|, then shuffle\b(?<=[Ss]earch (?:your|their) library[^\n]*)|, put it onto the battlefield\b(?<=Search your library[^\n]*)")]
    private static partial Regex ReadAsAWhole();

    /// <summary>Words a reader takes one for the other: a value that is read and not used survives the change.</summary>
    private static readonly (Regex Words, string[] Others)[] Interchangeable = new[]
    {
        "two three four five six", "creature artifact enchantment land planeswalker", "creatures artifacts enchantments lands",
        "white blue black red green", "nonwhite nonblue nonblack nonred nongreen", "Plains Island Swamp Mountain Forest",
        "flying trample haste vigilance lifelink deathtouch menace reach first_strike double_strike indestructible hexproof", "Flying Trample Haste Vigilance Lifelink Deathtouch Menace Reach",
        "hand graveyard library", "1 2 3 4", "+1 +2 +3", "-1 -2 -3", "{W} {U} {B} {R} {G}", "{1} {2} {3} {4}", "draw discard", "gain lose",
        "gains loses", "tap untap", "Tap Untap", "enters dies attacks blocks", "tapped untapped",
        "you_control an_opponent_controls you_don't_control", "target_opponent target_player each_opponent each_player",
    }.Select(line => line.Split(' ').Select(word => word.Replace('_', ' ')).ToArray())
        .Select(words => (new Regex(@"(?<![\w{+/-])(?:" + string.Join('|', words.Select(Regex.Escape)) + @")(?![\w}])"), words)).ToArray();

    // A sentence, a clause up to the next stop, the same clause up to the next joining word ("and gains haste" of "and gains
    // haste until end of turn"), a word that narrows a noun, and the first of a list of keywords. Each is looked for from
    // every place, since one clause can hold another ("only if you control an artifact and only as a sorcery").
    [GeneratedRegex(@"(?<=[.""]\ |^)(?=(?<sentence>[^.\n]+\.)(?=\ |$))
        |(?=(?<clause>(?<open>,?\ and|,?\ then|,?\ if|\ unless|\ as\ long\ as|\ only|,|\ or|\ that|\ with|\ without|\ until|\ on|\ under|\ to|\ from|\ for\ each)\ [^.,\n:""]+))
            (?=\k<open>(?<short>\ [^.,\n:""]+?)(?:\ and\ |\ until\ |[.,\n:""]|$))
        |\b(?=(?<limit>only\ [^.\n]+?\ and\ )only\ )
        |\b(?=(?<word>(?:another|other|attacking|blocking|tapped|untapped|basic|legendary|non[a-z]+)\ ))
        |^(?=(?<first>[A-Z][a-z]+(?:\ strike)?,\ )[a-z])", RegexOptions.Multiline | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Part();

    /// <summary>The words and parts of a text-built card's rules text that can be changed or taken out with nothing changing
    /// in the game.</summary>
    /// <param name="writtenInCode">The card has a factory or a definition of its own: a line the card
    /// has without its text is built there, and is left to the other checks. Any other line is read, and read whole.</param>
    /// <param name="inCode">Gets the numbers of the lines the card has without their text.</param>
    internal static List<string> Unread(CardEntity row, BuiltFingerprint.Types types, bool writtenInCode = false,
        ICollection<int>? inCode = null)
    {
        var unread = new List<string>();
        var builtInCode = new List<(int From, int To)>();
        var oracle = row.OracleText ?? "";
        // Reminder text has no rules meaning (CR 207.2): blanked, so a word keeps its place in the text.
        var rules = Reminder().Replace(oracle, m => new string(' ', m.Length));
        // Nor has a flavor word (CR 207.2d): what stands before the dash and is no keyword and no ability word.
        rules = FlavorWord().Replace(rules, m => ActivatedFrameFamily.IsRulesWord(m.Groups[1].Value) ? m.Value : new string(' ', m.Length));
        if (rules.Trim().Length == 0) return unread;
        var whole = BuiltFingerprint.Of(row, types);
        bool Unmoved(string text) => BuiltFingerprint.Same(whole, BuiltFingerprint.Of(BuiltFingerprint.Printing(row, text), types));
        // The control: text nothing reads changes nothing. A fingerprint that differs from build to build, or that holds
        // the text, would pass every word, so it fails here. A made-up line after the text, or before it (backup grants
        // what is printed below it, CR 702.165a), leaves the build alone. A spell is read whole or not at all, so for a
        // spell the control is the same row built again.
        if (!(IsSpell(row) ? Unmoved(oracle) : Unmoved(oracle + "\nXyzzy.") || Unmoved("Xyzzy.\n" + oracle)))
            unread.Add("(the build changes with nothing it reads changed: the check cannot judge this card)");
        var names = row.Name.Split(' ', ',');
        var asAWhole = ReadAsAWhole().Matches(rules).Cast<Match>().ToList();
        bool Builds(string text)
        {
            try
            {
                return Unmoved(text);
            }
            catch (Exception)
            {
                return false; // A card that no longer builds read the words.
            }
        }
        for (int from = 0, to; writtenInCode && from < oracle.Length; from = to + 1)
        {
            to = oracle.IndexOf('\n', from) is >= 0 and var end ? end : oracle.Length;
            var line = (from, to);
            if (!Builds(oracle[..from] + oracle[to..])) continue;
            builtInCode.Add(line);
            var number = rules[..from].Split('\n').Count(text => text.Trim().Length > 0) + 1;
            if (rules[from..to].Trim().Length > 0) inCode?.Add(number);
        }
        void Change(string what, int index, int length, string other)
        {
            if (builtInCode.Exists(line => index >= line.From && index < line.To)) return;
            if (!Builds(oracle[..index] + other + oracle[(index + length)..])) return;
            var line = rules[..index].Split('\n').Count(text => text.Trim().Length > 0);
            unread.Add(writtenInCode ? $"line {Math.Max(line, 1)}: {what}" : what);
        }
        bool Whole(Match m) => asAWhole.Any(p => m.Index >= p.Index && m.Index < p.Index + p.Length);
        foreach (Match word in Word().Matches(rules))
        {
            if (names.Contains(word.Value, StringComparer.Ordinal) || Whole(word)) continue;
            var other = word.Value[0] == '{' ? "{7}"
                : char.IsLetter(word.Value[0]) ? "xyzzy"
                : word.Value[0] is '+' or '-' or '−' ? word.Value[0] + "7" : "7";
            if (other == word.Value) other = other.Replace('7', '8');
            Change(word.Value, word.Index, word.Length, other);
        }
        // A word no reader knows unbinds the whole line, which says the line was matched and not that each part of it was
        // used. So a word is also changed for another a reader knows, and each part is taken out: a line that is still read
        // has to build something else.
        foreach (var kind in Interchangeable)
            foreach (Match word in kind.Words.Matches(rules))
            {
                if (names.Contains(word.Value, StringComparer.Ordinal) || Whole(word)) continue;
                foreach (var other in kind.Others.Where(other => other != word.Value).Take(2))
                    Change($"{word.Value} (as {other})", word.Index, word.Length, other);
            }
        foreach (Match part in Part().Matches(rules))
        {
            if (Whole(part)) continue;
            var lengths = new[] { "sentence", "clause", "limit", "word", "first" }.Select(name => part.Groups[name].Length)
                .Append(part.Groups["short"].Success ? part.Groups["open"].Length + part.Groups["short"].Length : 0);
            foreach (var length in lengths.Where(length => length > 0).Distinct())
                Change($"without \"{rules.Substring(part.Index, length).Trim()}\"", part.Index, length, "");
        }
        return unread.Distinct().ToList();
    }

    private static bool IsStaticLine(string line)
    {
        var body = AbilityWord().Replace(line, "");
        return !IsBareKeywordLine(body) && !Triggered().IsMatch(body) && !ActivatedKeyword().IsMatch(body)
            && !(CostColon().Match(body) is { Success: true } m && CostWords().IsMatch(m.Groups[1].Value));
    }

    [GeneratedRegex(@"^Equipped creature gets \+(\d+)/\+(\d+)\.$")]
    private static partial Regex EquippedGets();

    [Fact]
    [ExpectsContainedFault] // building the pool reports each flashback cost the engine cannot pay
    [Trait("ReleaseCohortFiltered", "check")]
    public void EveryLineOfAPlayableCard_IsBuilt()
    {
        var repo = EmbeddedCardRepository.Shared;
        var playable = new List<CardEntity>();
        // A filtered run (tools/card-guards.sh) asks about the listed cards only, so every list and floor below
        // is read for those cards only.
        var filter = CardFilter.Current;
        bool ListedEntry(string entry) => !filter.IsActive
            || filter.Names.Any(name => entry.StartsWith(name + ": ", StringComparison.Ordinal));
        foreach (var chunk in filter.Of(repo.Search(null, implementedOnly: false, limit: int.MaxValue), row => row.Name).Chunk(2000))
        {
            var refused = CardPlayability.RefusedIn(chunk.Select(r => r.Name), repo).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
            playable.AddRange(chunk.Where(r => !refused.Contains(r.Name)));
        }

        var problems = new List<string>();
        var uncounted = new List<string>();
        var fromText = new List<CardEntity>();
        var fromCode = new List<CardEntity>();
        var toPlay = new List<(CardEntity Row, string Line)>();
        var comparisons = ConstructedLineComparison.Discover();
        // The lines of a factory's or hand-written definition's card that only the card's own games prove.
        var ownGame = new Dictionary<string, int[]>(StringComparer.Ordinal);
        var handDefined = new HashSet<string>(StringComparer.Ordinal);
        var report = new ConstructedLineReport();
        NamedDeckBuild.Visit(playable, (row, canonical, built, seat) =>
        {
            var route = ConstructedLines.Route(built, canonical);
            uncounted.AddRange(Uncounted(canonical, built).Select(why => $"{row.Name}: {why}"));
            problems.AddRange(WithoutItsLimit(canonical, built).Select(why => $"{row.Name}: {why}"));
            if (route == "text binder")
            {
                // A reversible printing is its card twice; any other card of two faces is built by a definition.
                if (row.CanonicalRow is null && row.Faces.Count > 0)
                    problems.Add($"{row.Name}: a card of two faces built from text is not checked line by line");
                else if (row.CanonicalRow is null) fromText.Add(row);
            }
            else if (route != "generated definition" && built is Card card)
            {
                // A definition reads no text. A factory's card has the lines its factory leaves out read from the text.
                if (route != "hand-authored definition" && row.CanonicalRow is null && row.Faces.Count == 0) fromCode.Add(row);
                // A line its record proves by a real-game test of this card is played there. A line another comparison of
                // the catalog guard matches to what the card installs is compared there, part by part.
                var record = CardRecords.All.GetValueOrDefault(canonical.Name);
                if (row.CanonicalRow is null && record is not null)
                {
                    ownGame[row.Name] = record.Lines.Where(line => line.Line > 0 && line.ProvedBy.Count > 0
                        && !line.ProvedBy.Any(p => p.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal)))
                        .Select(line => line.Line).ToArray();
                    if (route == "hand-authored definition") handDefined.Add(row.Name);
                }
                var lines = PrintedLines.Of(canonical).Where(line => line.Number > 0
                    && record?.Lines.FirstOrDefault(r => r.Line == line.Number) is { } proof
                    && proof.ProvedBy.All(p => p.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal))).ToList();
                ConstructedLineBuild? compared = null;
                foreach (var line in lines)
                {
                    var printed = Reminder().Replace(line.RecordText, "").Trim();
                    if (printed.Length == 0) continue;
                    var families = record!.Lines.First(r => r.Line == line.Number).ProvedBy.SelectMany(FamiliesOf).ToList();
                    // A family of per-card games plays each card it claims.
                    if (!(built is Permanent && IsStaticLine(printed)) && families.Count > 0 && families.All(f => f.Info.Form == ProofForm.PerCardGames)) continue;
                    if (compared is null)
                    {
                        compared = new ConstructedLineBuild(canonical, canonical, card, seat, route, record, null, []);
                        foreach (var comparison in comparisons) compared.Run(comparison, report);
                    }
                    if (!compared.IsClaimed(line.Number)) toPlay.Add((row, printed));
                }
            }
        });
        var unread = new List<string>();
        // The builds of one card are independent of any other card's, and the order of the findings is fixed after.
        var found = new System.Collections.Concurrent.ConcurrentBag<string>();
        var builtInCode = new System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<int>>(StringComparer.Ordinal);
        Parallel.ForEach(fromText.Select(row => (Row: row, InCode: false)).Concat(fromCode.Select(row => (Row: row, InCode: true))), new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) },
            () => new BuiltFingerprint.Types(),
            (card, _, types) =>
            {
                OutsideAnyTest.Run(() =>
                {
                    var inCode = card.InCode ? builtInCode.GetOrAdd(card.Row.Name, _ => []) : null;
                    foreach (var word in Unread(card.Row, types, card.InCode, inCode)) found.Add($"{card.Row.Name}: {word}");
                });
                return types;
            },
            _ => { });
        unread.AddRange(found.Order(StringComparer.Ordinal));
        problems.AddRange(unread.Where(entry => !ReadAnotherWay.ContainsKey(entry) && !PartlyInCode.ContainsKey(LineOf(entry)))
            .Select(entry => $"read from the text, and nothing reads this word or part of it: {entry}"));

        problems.AddRange(uncounted.Where(why => !WithoutAnAbility.ContainsKey(why)));
        // A list only shrinks: an entry nothing needs is removed.
        var stale = WithoutAnAbility.Keys.Except(uncounted).Concat(ReadAnotherWay.Keys.Except(unread))
            .Concat(PartlyInCode.Keys.Except(unread.Select(LineOf))).ToList();
        problems.AddRange(stale.Where(ListedEntry).Select(entry => $"{entry}: listed, and no longer needed"));
        var notByPart = ownGame.SelectMany(card => card.Value
                .Where(line => handDefined.Contains(card.Key) || (builtInCode.TryGetValue(card.Key, out var inCode) && inCode.Contains(line)))
                .Select(line => $"{card.Key}: line {line}"))
            .Order(StringComparer.Ordinal).ToList();
        problems.AddRange(notByPart.Except(HandBuiltLines.Value).Select(entry =>
            $"{entry}: built in code and proved only by the card's own game, which may not assert every part: "
            + "build the line from its text or a generated definition, or prove it by a family"));
        problems.AddRange(HandBuiltLines.Value.Except(notByPart).Where(ListedEntry)
            .Select(entry => $"{entry}: listed, and no longer needed"));
        output.WriteLine($"lines built in code with only their own game: {notByPart.Count}");
        output.WriteLine($"playable {playable.Count}, built from text {fromText.Count}, from code {fromCode.Count}, lines shown by shape {toPlay.Count}");
        if (!filter.IsActive)
        {
            playable.Count.Should().BeGreaterThan(4000, "the check covers every playable card");
            fromText.Count.Should().BeGreaterThan(1000);
        }
        problems.AddRange(toPlay.Where(entry => !IsShownByShape(entry.Row, entry.Line))
            .Select(entry => $"{entry.Row.Name}: nothing shows that \"{entry.Line}\" is built (check its effect in IsShownByShape)"));
        foreach (var problem in problems) output.WriteLine("PROBLEM " + problem);
        problems.Should().BeEmpty("a card a game plays does something with every line it prints: give the card a definition "
            + "or a factory that builds the line, or refuse it");
    }

    /// <summary>A line of a factory or hand-written definition that nothing compares, by its shape: the card is played,
    /// here or by its family's theory. A shape with no check here fails.</summary>
    private static bool IsShownByShape(CardEntity row, string line)
    {
        // A family proved once in the six scenarios, on a card nothing compares: its own theory plays the card, or it is played here.
        if (PlayedByTheirFamily.Value.Contains(row.Name) && PlayedByFamily().IsMatch(line)) return true;
        if (TargetPump().Match(line) is { Success: true } pump)
            return TheTargetGets(row.Name, int.Parse(pump.Groups[1].Value), int.Parse(pump.Groups[2].Value), pump.Groups[3].Value);
        if (EquippedGets().Match(line) is { Success: true } gets)
            return EquippedCreatureGets(row.Name, int.Parse(gets.Groups[1].Value), int.Parse(gets.Groups[2].Value));
        return line == "This creature can't be blocked by creatures with power 2 or less." && OnlyGreaterPowerBlocks(row.Name);
    }

    /// <summary>A 2/2 may not block it and a 3/3 may (CR 509.1b).</summary>
    private static bool OnlyGreaterPowerBlocks(string name)
    {
        using var game = new TestGame();
        var attacker = (Creature)game.Place(game.Alice, name);
        return !BlockingPairInAGameTests.Allowed(game, attacker, (Creature)game.Place(game.Bob, "Grizzly Bears"))
            && BlockingPairInAGameTests.Allowed(game, attacker, (Creature)game.Place(game.Bob, "Hill Giant"));
    }

    [GeneratedRegex(@"^(?:Destroy target [a-z, ]+\.|Draw (?:a card|\w+ cards)\.|\{T\}: Add (?:\{\w\}|, |or )+\.|Return target [a-zA-Z0-9 ]+ from your graveyard to (?:your hand|the battlefield(?: tapped)?)\.|Counter target [a-zA-Z0-9,' ]*spell[a-zA-Z0-9 ]*\.)$")]
    private static partial Regex PlayedByFamily();

    [GeneratedRegex(@"^Target creature gets \+(\d+)/\+(\d+) and gains ([a-z ]+) until end of turn\.$")]
    private static partial Regex TargetPump();

    /// <summary>The cards the theories of these families play one by one.</summary>
    private static readonly Lazy<HashSet<string>> PlayedByTheirFamily = new(() => new[]
        { DestroyTargetLinesInAGameTests.Cards(), DrawCardsLinesInAGameTests.Cards(), TapForManaLinesInAGameTests.Cards(),
            GraveyardReturnSpellInAGameTests.Cards(), InstructionSpellInAGameTests.Cards() }
        .SelectMany(cards => ((IEnumerable<object[]>)cards).Select(card => (string)card[0])).ToHashSet(StringComparer.Ordinal));

    private static IEnumerable<WholeLineFamily> FamiliesOf(string citation) =>
        ConstructedLines.CitationReaders[citation[CardRecords.FamilyProofPrefix.Length..].Split('(')[0]];

    /// <summary>The spell cast on a creature gives it the bonus and the keyword, and both end with the turn (CR 514.2).</summary>
    private static bool TheTargetGets(string name, int power, int toughness, string keyword)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]));
        var bears = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var other = (Creature)game.Place(game.Alice, "Craw Wurm");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!);
        if (bears.HasEffectiveKeyword(keyword)
            || !game.CastAsync(game.Alice, spell, bears).GetAwaiter().GetResult()) return false;
        game.ResolveAsync().GetAwaiter().GetResult();
        var gets = (bears.Power, bears.Toughness) == (2 + power, 2 + toughness) && bears.HasEffectiveKeyword(keyword)
            && (other.Power, other.Toughness) == (6, 4) && !other.HasEffectiveKeyword(keyword);
        game.RunTurnAsync(game.Alice).GetAwaiter().GetResult();
        return gets && (bears.Power, bears.Toughness) == (2, 2) && !bears.HasEffectiveKeyword(keyword);
    }

    /// <summary>A printed limit on when or how often an ability is used (CR 602.5b, 602.5d, 603.2) that no ability of the
    /// card has. A limit is a flag of the ability on every way of building.</summary>
    private static List<string> WithoutItsLimit(CardEntity row, ICard card)
    {
        var missing = new List<string>();
        if (card is not Card built) return missing;
        var lines = PrintedRules(row).Select(line => Quoted().Replace(line, "")).ToList();
        var abilities = built.AbilitiesOfEveryFace.Select(a => a is Majik.Core.Effects.ConditionalSelfGrant grant ? grant.Ability : a).ToList();
        void Need(string limit, Func<IAbility, bool> has)
        {
            var printed = lines.Count(line => line.Contains(limit, StringComparison.OrdinalIgnoreCase));
            var have = printed == 0 ? 0 : abilities.Count(has);
            if (have < printed) missing.Add($"{have} abilities limited \"{limit}\", prints {printed}");
        }
        Need("Activate only as a sorcery", a => a is ActivatedAbility { IsSorcerySpeed: true, KeywordName: null } and not EquipActivatedAbility);
        Need("Activate only once each turn", a => a is ActivatedAbility { OnceEachTurn: true } or ManaAbility { OnceEachTurnLine: not null });
        Need("triggers only once each turn", a => a is TriggeredAbility { OnceEachTurnLine: not null });
        return missing;
    }

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex Quoted();

    private static bool EquippedCreatureGets(string name, int power, int toughness)
    {
        var t = LiveTable.Create(new Seat(Battlefield: [name, "Grizzly Bears", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes"]), new Seat());
        var equipment = t.In(t.Alice, ZoneType.Battlefield, name);
        var bear = (Creature)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var equipped = false;
        var seen = false;
        t.PreferTargets.Add(bear.InstanceId);
        t.RunAsync(p =>
        {
            seen |= bear.Power == 2 + power && bear.Toughness == 2 + toughness;
            if (equipped || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            var option = p.LegalActions?.ActivatableAbilities.FirstOrDefault(o => o.PermanentInstanceId == equipment.InstanceId);
            if (option is null) return null;
            equipped = true;
            return new ActivateAbilityCommand(equipment.InstanceId, option.AbilityId);
        }).GetAwaiter().GetResult();
        return seen;
    }

    /// <summary>The list is compared with main's, so a new card cannot join it by adding its row.</summary>
    [Fact]
    public void TheHandBuiltLines_OnlyShrink() =>
        Ratchet.Rises("hand-built-lines", tree => HandBuiltRows(tree.Read(HandBuiltPath) ?? Ratchet.Working.Read(HandBuiltPath)))
            .Should().BeEmpty("a line main does not list is a new one: build it from its text or a generated definition, or prove it by a family");

    [Fact]
    public void TheHandBuiltLines_FailOnANewCard() =>
        Ratchet.Compare("hand-built-lines", HandBuiltRows("Old Card: line 1\nNew Card: line 2\n"), HandBuiltRows("Old Card: line 1\nGone Card: line 1\n"), [])
            .Should().ContainSingle().Which.Should().Contain("New Card: line 2");

    private const string HandBuiltPath = "Majik.Core.Api.Tests/DoneRecords/HandBuiltLines.txt";

    private static IReadOnlyDictionary<string, int> HandBuiltRows(string? text) => Ratchet.Rows(text).ToDictionary(row => row[0], _ => 1);

    // ---- The guard proves itself on mutants ----

    private static readonly CardEntity Wurm = EmbeddedCardRepository.Shared.GetByName("Craw Wurm")!;

    /// <summary>Every problem the text checks find on a card that prints <paramref name="oracle"/>, built from it.</summary>
    private static List<string> ProblemsOfText(CardEntity like, string oracle)
    {
        var row = BuiltFingerprint.Printing(like, oracle, name: "Mutant of " + like.Name);
        var problems = new List<string>();
        NamedDeckBuild.Visit([row], (_, _, built, _) => problems.AddRange(Uncounted(row, built)), repository: new Named(row));
        OutsideAnyTest.Run(() => problems.AddRange(Unread(row, new BuiltFingerprint.Types())));
        return problems;
    }

    private sealed class Named(CardEntity row) : ICardRepository
    {
        private readonly ICardRepository _pool = EmbeddedCardRepository.Shared;
        public CardEntity? GetByName(string name) => name == row.Name ? row : _pool.GetByName(name);
        public IReadOnlyList<CardEntity> Search(string? q, bool implementedOnly, int limit, IReadOnlyList<string>? colors = null,
            IReadOnlyList<string>? types = null, IReadOnlyList<int>? cmcBuckets = null) =>
            _pool.Search(q, implementedOnly, limit, colors, types, cmcBuckets);
        public IReadOnlyList<CardEntity> GetByNames(IEnumerable<string> names) => _pool.GetByNames(names);
        public bool IsImplemented(string name) => _pool.IsImplemented(name);
        public void SetImplemented(string name, bool value) => throw new NotSupportedException();
    }

    [Fact]
    public void TheGuard_FailsOnNayaBattlemage_AsBuiltFromItsText()
    {
        var naya = EmbeddedCardRepository.Shared.GetByName("Naya Battlemage")!;
        ProblemsOfText(naya, naya.OracleText!).Should().Contain("1 activated abilities, prints 2");
    }

    /// <summary>An ability no printed line explains: the same card with one more ability than it prints fails.</summary>
    [Theory]
    [InlineData("When this creature enters, draw a card.", false, "1 activated abilities, prints only 0")]
    [InlineData("When this creature enters, draw a card.", true, "2 triggered abilities, prints only 1")]
    [InlineData("Trample", true, "1 triggered abilities, prints only 0")]
    public void TheGuard_FailsOnAnAbilityNoLineExplains(string line, bool triggered, string expected)
    {
        var row = BuiltFingerprint.Printing(Wurm, line, name: "Mutant of " + Wurm.Name);
        List<string> printed = [], withOneMore = [];
        NamedDeckBuild.Visit([row], (_, _, built, seat) =>
        {
            printed.AddRange(Uncounted(row, built));
            var card = (Card)built;
            card.AddAbility(triggered
                ? new TriggeredAbility(card, seat, Triggers.OnEnterBattlefieldSelf(card))
                : new ActivatedAbility(card, seat));
            withOneMore.AddRange(Uncounted(row, built));
        }, repository: new Named(row));
        printed.Should().BeEmpty();
        withOneMore.Should().Equal(expected);
    }

    [Theory]
    [InlineData("Craw Wurm gets +1/+1 for each Forest you control.", "Forest")]
    [InlineData("Craw Wurm's power and toughness are each equal to the number of Forests you control.", "Forests")]
    [InlineData("Craw Wurm gets +2/+2 as long as you control a Forest.", "+2")]
    [InlineData("Other creatures you control get +1/+1.", "creatures")]
    [InlineData("Whenever a lizard sings, draw a card.", "lizard")]
    public void TheGuard_FailsOnALineNothingBuilds(string line, string word) =>
        ProblemsOfText(Wurm, "Trample\n" + line).Should().Contain(word);

    /// <summary>A near miss: the trigger is read, one part of it is not.</summary>
    [Theory]
    [InlineData("When this creature enters, draw a card. Lizards sing.", "Lizards")]
    [InlineData("When this creature enters, you gain 3 life and lizards sing.", "lizards")]
    public void TheGuard_FailsOnAPartNothingBuilds(string line, string word) =>
        ProblemsOfText(Wurm, line).Should().Contain(word);

    /// <summary>Changing a word for one no reader knows unbinds the line, so a part that is matched and then ignored is seen
    /// only when it is taken out, or changed for a word the reader knows, and the build is the same.</summary>
    [Theory]
    [InlineData("{2}{U}: Draw a card. Activate only as a sorcery and only once each turn.", "without \"only as a sorcery and\"")]
    [InlineData("Whenever a creature with flying dies, you gain two life and draw a card.", "without \"and draw a card\"")]
    [InlineData("Whenever a creature with flying dies, you gain two life and draw a card.", "two (as three)")]
    [InlineData("Return target tapped creature to its owner's hand until end of turn.", "without \"until end of turn\"")]
    [InlineData("Return target tapped creature to its owner's hand until end of turn.", "without \"tapped\"")]
    public void EachPartOfALineIsTakenOut(string line, string part) =>
        ProblemsOfText(Wurm, line).Should().Contain(part);

    [Theory]
    [InlineData("Trample")]
    [InlineData("Flying, vigilance")]
    [InlineData("Trample (This creature can deal excess combat damage to the player it's attacking.)")]
    [InlineData("{T}: Add {G}.")]
    [InlineData("When this creature enters, you gain 3 life.")]
    [InlineData("Leap of Faith — When this creature enters, you gain 3 life.")]
    public void TheGuard_PassesALineThatIsBuilt(string line) => ProblemsOfText(Wurm, line).Should().BeEmpty();

    /// <summary>"Exile seven other cards from your graveyard": Bone Dragon is not one of the seven, so six others cannot
    /// pay (CR 602.2b, 118.3).</summary>
    [Theory]
    [InlineData(6, false)]
    [InlineData(7, true)]
    public async Task ACardIsNotExiledForItsOwnReturn(int others, bool returns)
    {
        using var game = new TestGame();
        var dragon = game.Place(game.Alice, "Bone Dragon", ZoneType.Graveyard);
        for (var i = 0; i < others; i++) game.Place(game.Alice, "Craw Wurm", ZoneType.Graveyard);
        game.AddMana(game.Alice, "3BB");
        (await game.ActivateAsync(game.Alice, dragon.Abilities.OfType<ActivatedAbility>().Single())).Should().Be(returns);
        await game.ResolveAsync();
        dragon.Zone.Should().Be(returns ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    /// <summary>Boseiju's "an opponent controls" is no word of the text the game reads again: its target request
    /// restricts it, so only the opponent's land is offered (CR 115.1).</summary>
    [Fact]
    public async Task AListedRestrictionIsApplied()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Boseiju, Who Endures"], Battlefield: ["Wastes", "Forest", "Sol Ring"]),
            new Seat(Battlefield: ["Wind-Scarred Crag"]));
        var card = t.In(t.Alice, ZoneType.Hand, "Boseiju, Who Endures");
        var theirs = t.In(t.Bob, ZoneType.Battlefield, "Wind-Scarred Crag");
        List<Guid>? offered = null;
        t.Observe = p =>
        {
            if (p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) && p.Candidates is { } candidates)
                offered ??= candidates.Select(c => c.InstanceId).ToList();
        };
        var sent = false;
        await t.RunAsync(p =>
        {
            if (sent || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            var option = p.LegalActions?.ActivatableAbilities.FirstOrDefault(o => o.PermanentInstanceId == card.InstanceId);
            if (option is null) return null;
            sent = true;
            return new ActivateAbilityCommand(card.InstanceId, option.AbilityId);
        });
        offered.Should().Equal(theirs.InstanceId);
    }

    [Theory]
    [InlineData("Arid Mesa", "Plains")]
    [InlineData("Bloodstained Mire", "Swamp")]
    [InlineData("Flooded Strand", "Island")]
    [InlineData("Marsh Flats", "Swamp")]
    [InlineData("Misty Rainforest", "Forest")]
    [InlineData("Polluted Delta", "Swamp")]
    [InlineData("Scalding Tarn", "Mountain")]
    [InlineData("Verdant Catacombs", "Forest")]
    [InlineData("Windswept Heath", "Forest")]
    [InlineData("Wooded Foothills", "Forest")]
    public async Task AFetchLand_PutsTheCardOntoTheBattlefield(string name, string basic)
    {
        var t = LiveTable.Create(new Seat(Battlefield: [name], Library: [basic]), new Seat());
        var land = t.In(t.Alice, ZoneType.Battlefield, name);
        var found = t.In(t.Alice, ZoneType.Library, basic);
        var sent = false;
        await t.RunAsync(p =>
        {
            if (sent || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            var option = p.LegalActions?.ActivatableAbilities.FirstOrDefault(o => o.PermanentInstanceId == land.InstanceId
                && o.Kind == "Activated");
            if (option is null) return null;
            sent = true;
            return new ActivateAbilityCommand(land.InstanceId, option.AbilityId);
        });
        land.Zone.Should().Be(ZoneType.Graveyard);
        found.Zone.Should().Be(ZoneType.Battlefield);
    }
}
