using Majik.TestSupport;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4370 — CR 603.5, 608.2d: a "you may" in a triggered ability is its
/// controller's choice, made as the ability resolves. Every implemented card
/// with a trigger line that says "you may" (reminder text aside) is run
/// through a real game: deck-built, cast or put on the battlefield, and made
/// to trigger by a real game action chosen from the line (it enters, it
/// attacks, it dies to Vindicate, a spell is cast, a land is played, an
/// upkeep or end step arrives). The check records whether a question (a
/// yes/no, a pick, a payment that can be declined) reached Alice's seat while
/// that card's triggered ability was resolving.
/// <para>
/// The verdicts that are not "asks" are checked in as <c>triggered-may-inventory.tsv</c>
/// (regenerate with <c>MAJIK_UPDATE_TRIGGERED_MAY_INVENTORY=1</c>). Verdicts:
/// "asks"; "not-asked" (it resolved and nothing was asked: fails unless the
/// card is in <see cref="NotAskedKnown"/>, shrink-only, each with its item or
/// its reason); "unmeasured" (no game action here made it trigger and
/// resolve); "permission" (every "you may" on the card grants permission to
/// play or cast later, which is used, not asked, CR 601.2, 305.1).
/// A "you may" that starts the instruction is also checked statically by
/// <c>OptionalTriggerGuardTests</c> (#4141).
/// </para>
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TriggeredMayInventoryTests
{
    private readonly ITestOutputHelper _out;
    public TriggeredMayInventoryTests(ITestOutputHelper output) => _out = output;

    /// <summary>Cards whose trigger resolved here without asking. Shrink-only;
    /// each names its item, or why there was nothing to choose.</summary>
    private static readonly Dictionary<string, string> NotAskedKnown = new(StringComparer.Ordinal)
    {
        // Nothing to choose here: a cost that cannot be paid is not offered (CR 118.3, 602.2b); Alice has no energy.
        ["Glint-Sleeve Siphoner"] = "correct: no energy to pay {E}{E}",
        ["Guide of Souls"] = "correct: no energy to pay {E}{E}{E}",
        ["Voltaic Brawler"] = "correct: no energy to pay {E}",
        ["Ugin's Labyrinth"] = "correct: no colorless card with mana value 7 or greater in hand",
        ["Kraul Harpooner"] = "#4378: the fight is not built, so nothing is asked",
    };

    private static readonly string[] Lands =
    [
        "Plains", "Plains", "Plains", "Plains", "Island", "Island", "Island", "Island",
        "Swamp", "Swamp", "Swamp", "Swamp", "Mountain", "Mountain", "Mountain", "Mountain",
        "Forest", "Forest", "Forest", "Forest", "Wastes", "Wastes", "Wastes", "Wastes",
    ];

    /// <summary>Four card types and more in each graveyard (delirium, CR 702.105).</summary>
    private static readonly string[] Graveyard = ["Grizzly Bears", "Lightning Bolt", "Mind Stone", "Island", "Ghostly Prison"];

    /// <summary>Alice's library from the top: a permanent of mana value 0, an
    /// instant, a land, an artifact, a creature, … so a look-at or reveal has
    /// something to choose.</summary>
    private static readonly string[] Library =
        ["Memnite", "Lightning Bolt", "Mountain", "Mind Stone", "Grizzly Bears", "Counterspell", "Ghostly Prison", "Island", "Forest", "Swamp"];

    /// <summary>A card whose choice needs a different library top.</summary>
    private static readonly Dictionary<string, string[]> LibraryFor = new(StringComparer.Ordinal)
    {
        // "If it's a land card, you may put it onto the battlefield."
        ["Wickerfolk Thresher"] = ["Mountain", "Memnite", "Lightning Bolt", "Mind Stone", "Grizzly Bears", "Counterspell", "Ghostly Prison", "Island", "Forest", "Swamp"],
    };

    private static readonly Regex TriggerStart = new(
        @"^(?:[A-Z][A-Za-z' ]* — )?(When|Whenever|At the beginning)\b", RegexOptions.Compiled);

    private static readonly Regex YouMay = new(@"\byou may (?<rest>[^.]*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>A "you may" that grants permission to play or cast later
    /// ("Until end of turn, you may play that card"), not a choice made as the
    /// ability resolves.</summary>
    private static readonly Regex Permission = new(
        @"^(?:play an additional land|(?:play|cast) (?:that card|those cards|it|them|the exiled card|that spell)\b)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static string WithoutReminder(string line) => Regex.Replace(line, @"\([^)]*\)", "").Trim();

    private static string SelfAsThis(CardEntity card, string text)
    {
        if (text.Contains(" named ", StringComparison.Ordinal))
            return SelfReference.MarkNames(text, card, "this");
        var shortName = card.Name.Split(',')[0];
        return text.Replace(card.Name, "this").Replace(shortName, "this");
    }

    /// <summary>The trigger lines of the card that say "you may" (reminder text aside).</summary>
    private static List<string> MayLines(CardEntity card)
    {
        IEnumerable<string> paragraphs = (card.OracleText ?? "").Split('\n');
        if (StationSections.Of(card, out _) is { } sections)
        {
            var bodies = sections.Lines.ToDictionary(line => line.Line.Number, line => line.Body);
            paragraphs = PrintedLines.Of(card).Skip(1).Select(line => bodies.GetValueOrDefault(line.Number, line.Text));
        }
        return paragraphs.Select(line => WithoutReminder(SelfAsThis(card, line.Trim())))
            .Where(line => TriggerStart.IsMatch(line) && YouMay.IsMatch(line)).ToList();
    }

    private static int? StationAttackAt(CardEntity card, string line)
    {
        if (!Regex.IsMatch(line, @"^Whenever this [\p{L}]+ attacks\b", RegexOptions.IgnoreCase)
            || StationSections.Of(card, out _) is not { } sections) return null;
        return sections.Lines.FirstOrDefault(under => WithoutReminder(SelfAsThis(card, under.Body)) == line)?.Counters;
    }

    private static bool IsPermissionOnly(string line)
    {
        foreach (var sentence in line.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (Match m in YouMay.Matches(sentence))
            {
                var rest = m.Groups["rest"].Value.Trim();
                var permission = Permission.IsMatch(rest)
                    && (Regex.IsMatch(sentence, @"\b(this turn|until|during)\b", RegexOptions.IgnoreCase) || rest.StartsWith("play an additional land", StringComparison.OrdinalIgnoreCase));
                if (!permission) return false;
            }
        }
        return true;
    }

    public static IEnumerable<(string Name, string Line)> Candidates()
    {
        var repo = new EmbeddedCardRepository();
        return repo.SearchWithRules(limit: 100_000)
            .Where(e => !e.Name.Contains("//", StringComparison.Ordinal))
            .Select(e => (e.Name, Lines: MayLines(e), e.TypeLine))
            .Where(c => c.Lines.Count > 0)
            .GroupBy(c => c.Name, StringComparer.Ordinal).Select(g => g.First())
            .OrderBy(c => c.Name, StringComparer.Ordinal)
            .Select(c => (c.Name, c.Lines.FirstOrDefault(l => !IsPermissionOnly(l)) ?? "permission:" + c.Lines[0]));
    }

    private enum Drive
    {
        Cast, Dies, OtherDies, Battlefield, CastTargetingSource, LinkedExileHit, ChosenTypeLibrary, OpponentCastCounter,
        OpponentCastTargetingYou, OpponentAttacks, LoneAttacker, GroupOfAttackers,
        EquipmentEnters, EnchantmentEnters, EquippedAttack, EquippedHit, DragonEntersWithGraveyardSource, BeholdDragonOnEntry, OwnedCommanderOnEntry, RetargetSecondCast,
        DragonEntersWithBattlefieldSource, StationAttack, FirstInstantOrSorcery, RevealOddOnAttack, SelfHit, LifeGain, Sacrifice, SacrificeFood,
        Draw, SnowEnters, TokenBatchEnters, EnchantedHit, ActionCompleted, DefenderDies, OpponentArtifactDies, PlayerTakesDamage, Unmeasured, RaidEntry, OpponentPlaysLand,
    }

    private const string ReturnForRedAfterDragon =
        "Whenever a Dragon you control enters, you may pay {R}. If you do, return this card from your graveyard to your hand.";

    /// <summary>A spell Alice can cast to match the trigger, when the regular battlefield fixture lacks one.</summary>
    private static string? OwnCastFor(string line) =>
        ActionCompletionSpell(line) ?? Regex.Match(line, @"^Whenever (?:you cast|a player casts) an? (?<kind>[^,]+) spell(?<bound> with mana value \d+ or greater)?,")
            .Groups["kind"].Value switch
        {
            "enchantment" => "Ghostly Prison",
            "Aura" => "Alexi's Cloak",
            "Spirit or Arcane" => "Blessed Spirits",
            "Bolas planeswalker" => "Nicol Bolas, Planeswalker",
            "colorless" when line.Contains("spell with mana value 7 or greater", StringComparison.Ordinal) => "Meteor Golem",
            "white" => "Isamaru, Hound of Konda",
            "blue" => "Merfolk of the Pearl Trident",
            "black" => "Dark Ritual",
            "green" => "Llanowar Elves",
            "Goblin" => "Goblin Guide",
            "Wizard" => "Faerie Seer",
            _ => null,
        };

    private static string? ActionCompletionSpell(string line)
    {
        var comma = line.IndexOf(", ", StringComparison.Ordinal);
        if (comma < 0) return null;
        return line[..comma] switch
        {
            "Whenever you surveil" or "Whenever you scry or surveil" => "Notion Rain",
            "Whenever a creature you control explores" => "Merfolk Branchwalker",
            "Whenever a creature you control connives" => "Raffine's Informant",
            // CR 701.54d: a spell that tempts you has you choose a Ring-bearer.
            "Whenever the Ring tempts you" or "Whenever you choose a creature as your Ring-bearer" => "Birthday Escape",
            _ => null,
        };
    }

    private static Drive DriveFor(string line)
    {
        var comma = line.IndexOf(", ", StringComparison.Ordinal);
        if (line.StartsWith("Whenever a creature you control attacks alone, you may tap target creature", StringComparison.Ordinal))
            return Drive.LoneAttacker;
        if (line.StartsWith("Whenever you're dealt damage, ", StringComparison.Ordinal)
            || line.StartsWith("Whenever a source an opponent controls deals damage to you, ", StringComparison.Ordinal))
            return Drive.PlayerTakesDamage;
        if (ActionCompletionSpell(line) is not null) return Drive.ActionCompleted;
        if (line.StartsWith("Raid — When this creature enters, if you attacked this turn, ", StringComparison.Ordinal))
            return Drive.RaidEntry;
        const string paidSelfHit = "Whenever this deals combat damage to a player, you may pay ";
        const string paidResult = ". If you do, ";
        if (line.StartsWith(paidSelfHit, StringComparison.Ordinal)
            && line.IndexOf(paidResult, StringComparison.Ordinal) is >= 0 and var result
            && FixedGroupDamageWords.Read(line[(result + paidResult.Length)..]) is not null)
            return Drive.SelfHit;
        if (comma >= 0 && WholeHandRedrawPhrase.Starts(line[(comma + 2)..]))
        {
            var head = line[..comma];
            if (head is "When this enters" or "When this enters or dies") return Drive.Cast;
            if (head == "Whenever this attacks") return Drive.Battlefield;
            if (head == "Whenever this deals combat damage to a player") return Drive.SelfHit;
        }
        if (line.EndsWith(", " + RevealTopCastInstructionGame.Counted + ".", StringComparison.Ordinal)) return Drive.Cast;
        if (line.EndsWith(", " + RevealTopCastInstructionGame.Odd + ".", StringComparison.Ordinal)) return Drive.RevealOddOnAttack;
        // Self names become bare "this" here. Exercise the printed event before observing the library choice.
        var look = line.IndexOf(", look at ", StringComparison.Ordinal);
        if (look >= 0 && (TopTakeObserver.Reads(line[(look + 2)..])
            || LookAssignmentsObserver.LibraryWitness(line[(look + 2)..]) is not null))
        {
            var head = line[..look];
            if (head is "When this enters" or "When this creature enters" or "Whenever this enters or attacks") return Drive.Cast;
            if (head == "When this dies") return Drive.Dies;
            if (head is "Whenever this attacks" or "Whenever you attack" or YouAttackEventGame.Birds
                or "At the beginning of combat on your turn") return Drive.Battlefield;
            if (head == "Whenever this deals combat damage to a player") return Drive.SelfHit;
            if (head == "Whenever an artifact you control enters") return Drive.EquipmentEnters;
            if (head == "Constellation — Whenever an enchantment you control enters") return Drive.EnchantmentEnters;
            if (head == "Whenever you sacrifice a Food") return Drive.SacrificeFood;
            if (head == "Whenever two or more creatures you control attack a player") return Drive.GroupOfAttackers;
        }
        if (line.Contains("Whenever you cast your second spell each turn, ", StringComparison.Ordinal)
            && line.EndsWith(CopyTriggeringCastRow.Words + ".", StringComparison.Ordinal))
            return Drive.RetargetSecondCast;
        if (line.StartsWith("Whenever you cast your first instant or sorcery spell each turn, ", StringComparison.Ordinal)
            && (line.EndsWith(CopyCastRow.Words + ".", StringComparison.Ordinal)
                || line.Contains(LesserSharedTypeCastRow.Prefix, StringComparison.Ordinal)))
            return Drive.FirstInstantOrSorcery;
        // The choice is made later, when the copy is made (CR 707.10c), not as this ability resolves.
        if (Regex.IsMatch(line, @"\bcopy the next\b")) return Drive.Unmeasured;
        if (Regex.IsMatch(line, @"^When(?:ever)? this(?: [a-z]+)? enters, you may behold a Dragon\."))
            return Drive.BeholdDragonOnEntry;
        if (line == "When this creature enters, " + OwnedCommanderEntryPartition.Instruction + ".")
            return Drive.OwnedCommanderOnEntry;
        const string selfEntry = "When this enters, ";
        const string optionalSearch = " enters, you may ";
        if (line.StartsWith("When this", StringComparison.Ordinal)
            && line.IndexOf(optionalSearch, StringComparison.Ordinal) is >= 0 and var search
            && IsEntrySearchChoice(line[(search + optionalSearch.Length)..]))
            return Drive.Cast;
        if (comma >= 0)
        {
            var eventText = line[..comma];
            var instruction = line[(comma + 2)..];
            if (eventText is "Whenever enchanted creature deals damage to an opponent"
                or "Whenever enchanted creature deals combat damage to an opponent"
                or "Whenever enchanted creature deals combat damage to a player"
                && instruction is "you may draw a card."
                    or "you may return target creature card from your graveyard to your hand.")
                return Drive.EnchantedHit;
            if (eventText == AttachedCombatDamageEventGame.Equipped
                && instruction is "you may draw a card." or "you may draw a card. If you do, discard a card.")
                return Drive.EquippedHit;
        }
        const string enchantedChoice = "Whenever enchanted creature deals combat damage to a player, you may ";
        if (line.StartsWith(enchantedChoice, StringComparison.Ordinal)
            && QualifiedLibrarySearchObserver.Reads(line[enchantedChoice.Length..])) return Drive.EnchantedHit;
        const string equippedChoice = "Whenever equipped creature attacks, you may ";
        if (line.StartsWith(equippedChoice, StringComparison.Ordinal)
            && (QualifiedLibrarySearchObserver.Reads(line[equippedChoice.Length..])
                || line.AsSpan(equippedChoice.Length).SequenceEqual("have target creature block it this turn if able.")
                || line.AsSpan(equippedChoice.Length).StartsWith("sacrifice a Forest. If you do, ", StringComparison.Ordinal)))
            return Drive.EquippedAttack;
        if (comma >= 0 && line.AsSpan(comma + 2).SequenceEqual("you may draw a card.")
            && line[..comma] is "Whenever a creature attacks you or a planeswalker you control"
                or "Whenever a creature with flying attacks")
            return Drive.OpponentAttacks;
        if (comma >= 0 && MillInstructionGame.Read(line[(comma + 2)..].TrimEnd('.')) is not null)
        {
            if (line.StartsWith(equippedChoice, StringComparison.Ordinal)) return Drive.EquippedAttack;
            if (line.StartsWith("Whenever another snow permanent you control enters, ", StringComparison.Ordinal)) return Drive.SnowEnters;
            if (line.StartsWith("Whenever you draw a card, ", StringComparison.Ordinal)) return Drive.Draw;
        }
        if (line.StartsWith(selfEntry, StringComparison.Ordinal)
            && HandEntryRows.HasCountedEntryWords(line[selfEntry.Length..])) return Drive.Cast;
        if (Regex.IsMatch(line, @"^(?:[A-Z][A-Za-z' ]* — )?When you cast this spell")) return Drive.Cast;
        if (Regex.IsMatch(line, @"^(?:[A-Z][A-Za-z' ]* — )?When(?:ever)? this (?:[a-z]+|Equipment|Vehicle)(?: or [a-z]+)? enters\b"))
            return Drive.Cast;
        if (Regex.IsMatch(line, @"^(?:[A-Z][A-Za-z' ]* — )?When(?:ever)? this (?:[a-z]+|Equipment) (?:enters or |or another [^,]+? )?(?:dies|is put into a graveyard from the battlefield)")) return Drive.Dies;
        // Destroying the source also exercises an unconditional leave trigger (CR 603.6c).
        if (Regex.IsMatch(line, @"^When this(?: [a-z]+)? leaves the battlefield,")) return Drive.Dies;
        if (Regex.IsMatch(line, @"^Whenever this or another [^,]+ dies,")) return Drive.Dies;
        if (line.StartsWith("Whenever a creature you control with defender dies, ", StringComparison.Ordinal)) return Drive.DefenderDies;
        if (line.StartsWith("Whenever an artifact is put into an opponent's graveyard from the battlefield, ", StringComparison.Ordinal))
            return Drive.OpponentArtifactDies;
        if (Regex.IsMatch(line, @"^Whenever (?:a|an|another) [^,]*(?:dies|is put into a graveyard from the battlefield)")) return Drive.OtherDies;
        if (line.EndsWith(", if there are cards exiled with it, you may play one of them without paying its mana cost.", StringComparison.Ordinal))
            return Drive.LinkedExileHit;
        if (line == LinkedCreatureTypeLibraryFamily.Look) return Drive.ChosenTypeLibrary;
        if (line == "Whenever this attacks, " + ExileTopOfEachLibraryAndCastSpellsEffectFamily.Words + ".") return Drive.Battlefield;
        if (Regex.IsMatch(line, @"^(?:[A-Z][A-Za-z' ]* — )?Whenever you cast [^,]+ spell that targets this(?: [a-z]+)?[,]"))
            return Drive.CastTargetingSource;
        if (line.StartsWith("Whenever an opponent casts a spell that targets you", StringComparison.Ordinal))
            return Drive.OpponentCastTargetingYou;
        if (line.StartsWith("Whenever this creature becomes tapped, ", StringComparison.Ordinal)) return Drive.Battlefield;
        if (line.StartsWith("Whenever this creature deals combat damage to a player, you may exile ", StringComparison.Ordinal)
            && line.EndsWith(" from that player's graveyard.", StringComparison.Ordinal))
            return Drive.SelfHit;
        if (line.StartsWith("Whenever a creature you control deals combat damage to a player, ", StringComparison.Ordinal))
            return Drive.Battlefield;
        if (line.StartsWith("Whenever this Vehicle attacks, you may sacrifice ", StringComparison.Ordinal))
            return Drive.SelfHit;
        if (Regex.IsMatch(line, @"^(?:[A-Z][A-Za-z' ]* — )?(Whenever this [a-z]+ (?:enters or )?attacks|Whenever you attack|Whenever this [a-z]+ deals combat damage to a player|Whenever (?:you|a player) casts?\b|Whenever a land you control enters|Whenever (?:another|a) (?:nontoken )?(?:creature|permanent) (?:you control )?[^,]*enters|At the beginning of (?:your|each) (?:upkeep|end step)|At the beginning of your second main phase|At the beginning of the end step)")) return Drive.Battlefield;
        if (Regex.IsMatch(line, @"^Whenever an Equipment you control enters,")
            || line.StartsWith("Whenever an artifact enters, you may untap ", StringComparison.Ordinal)) return Drive.EquipmentEnters;
        if (comma >= 0 && line[..comma].EndsWith(WatchedEntryEventGame.TokenBatch, StringComparison.Ordinal))
            return Drive.TokenBatchEnters;
        if (line.StartsWith(LifeGainEventGame.Head + ", ", StringComparison.Ordinal)) return Drive.LifeGain;
        if (line.StartsWith(SacrificeTriggerFamily.Head, StringComparison.Ordinal)
            && comma > SacrificeTriggerFamily.Head.Length
            && SacrificeTriggerFamily.ReadHead(line[..comma], null) is
                { What: ObjectFilter.AnyObject or ObjectFilter.HasCardType { Type: CardType.Creature } })
            return Drive.Sacrifice;
        if (line.StartsWith(AttachedCombatDamageEventGame.Equipped + ", you gain ", StringComparison.Ordinal)
            && line.EndsWith(AttachedHitLifeReturnEffectGame.Return + ".", StringComparison.Ordinal))
            return Drive.EquippedHit;
        if (line.EndsWith(", " + GroupedDamageHandEntryRow.Instruction + ".", StringComparison.Ordinal)) return Drive.Battlefield;
        if (line.StartsWith("At the beginning of combat on your turn, you may sacrifice ", StringComparison.Ordinal))
            return Drive.Battlefield;
        if (line.StartsWith("At the beginning of your first main phase, you may blight ", StringComparison.Ordinal))
            return Drive.Battlefield;
        if (line.StartsWith("At the beginning of combat on your turn, you may pay ", StringComparison.Ordinal)
            && line.Contains(". If you do, support ", StringComparison.Ordinal)) return Drive.Battlefield;
        if (line == ReturnForRedAfterDragon) return Drive.DragonEntersWithGraveyardSource;
        if (line.StartsWith("Whenever a Dragon you control enters, you may have ", StringComparison.Ordinal))
            return Drive.DragonEntersWithBattlefieldSource;
        if (line == "Whenever an opponent casts a spell, you may put a +1/+1 counter on this creature.") return Drive.OpponentCastCounter;
        if (line.StartsWith("Whenever an opponent plays a land, ", StringComparison.Ordinal)) return Drive.OpponentPlaysLand;
        return Drive.Unmeasured;
    }

    private static bool IsEntrySearchChoice(string words)
    {
        if (QualifiedSearchWords.Read(words.TrimEnd('.')) is not null || QualifiedLibrarySearchObserver.Reads(words)) return true;
        const string paid = ". If you do, ";
        return words.StartsWith("sacrifice ", StringComparison.Ordinal)
            && words.IndexOf(paid, StringComparison.Ordinal) is >= 0 and var after
            && QualifiedLibrarySearchObserver.Reads(words[(after + paid.Length)..]);
    }

    private sealed record Measure(bool Resolved, bool Asked, string Problems, string Asks);

    private static readonly HashSet<string> NotAQuestion = new(StringComparer.Ordinal)
    {
        nameof(PassPriorityCommand), nameof(MulliganCommand), nameof(DeclareAttackersCommand),
        nameof(DeclareBlockersCommand), nameof(OrderTriggersCommand),
    };

    private static bool IsAQuestion(PromptDto p) =>
        p.ExpectedKinds.Any(k => !NotAQuestion.Contains(k) && k != nameof(ChooseManaCommand) && k != nameof(CancelCastCommand))
        // A payment the seat can back out of is a question ("you may pay").
        || (p.ExpectedKinds.Contains(nameof(ChooseManaCommand)) && p.ExpectedKinds.Contains(nameof(CancelCastCommand)));

    private static async Task<Measure> Play(string name, Drive drive, string typeLine, string? ownCast, bool tapPayment,
        int? stationAt)
    {
        var isLand = typeLine.Contains("Land", StringComparison.Ordinal);
        var inHand = drive is Drive.Cast or Drive.LinkedExileHit or Drive.ChosenTypeLibrary
            or Drive.BeholdDragonOnEntry or Drive.OwnedCommanderOnEntry or Drive.RaidEntry;
        var inGraveyard = drive == Drive.DragonEntersWithGraveyardSource;
        var sourceZone = inHand ? ZoneType.Hand : inGraveyard ? ZoneType.Graveyard : ZoneType.Battlefield;
        var hand = new List<string> { "Mountain", "Lightning Bolt", "Memnite", "Grizzly Bears", "Vindicate", "Mind Stone" };
        if (inHand) hand.Insert(0, name);
        if (drive == Drive.EquipmentEnters) hand.Add("Bonesplitter");
        if (drive == Drive.EnchantmentEnters) hand.Add("Ghostly Prison");
        if (drive == Drive.LifeGain) hand.Add("Sacred Nectar");
        if (drive == Drive.Draw) hand.Add("Opt");
        if (drive == Drive.SnowEnters) hand.Add("Snow-Covered Island");
        if (drive == Drive.TokenBatchEnters) hand.Add("Raise the Alarm");
        if (drive == Drive.FirstInstantOrSorcery) hand.Add("Lightning Strike");
        if (drive == Drive.CastTargetingSource) hand.Add("Giant Growth");
        if (ownCast is not null) hand.Add(ownCast);
        // Something for "you may put a Soldier creature card from your hand" to choose.
        if (name == "Preeminent Captain") hand.Add("Elite Vanguard");
        // A land left to put from the hand once the game has played its Mountain.
        if (name is "Chulane, Teller of Tales" or "Loam Dweller") hand.Add("Forest");
        if (inGraveyard || drive is Drive.BeholdDragonOnEntry or Drive.DragonEntersWithBattlefieldSource) hand.Add("Dragon Whelp");
        var oracle = EmbeddedCardRepository.Shared.GetByName(name)?.OracleText ?? "";
        var needsLifeChange = drive == Drive.Battlefield
            && oracle.Contains("At the beginning of your end step, if you gained or lost life this turn, look at the top ", StringComparison.Ordinal);
        if (needsLifeChange) hand.Add("Sacred Nectar");
        var look = TopTakeObserver.Match(oracle);
        var lookWitness = (look.Success ? TopTakeObserver.Witnesses(look.Value).FirstOrDefault() : null)
            ?? LookAssignmentsObserver.LibraryWitness(oracle);
        var library = lookWitness is not null ? Enumerable.Repeat(lookWitness, Library.Length).ToArray()
            : drive is Drive.LinkedExileHit or Drive.ChosenTypeLibrary ? Enumerable.Repeat("Grizzly Bears", Library.Length).ToArray()
            : drive == Drive.RevealOddOnAttack ? [.. Library.Skip(1), Library[0]]
            : LibraryFor.GetValueOrDefault(name, Library);
        // The attacking creatures may already be tapped. A fixed tap offer needs untapped creatures left
        // behind, including a creature that can pay for a specified subtype (CR 118.3, 702.73a).
        string[] tapFodder = tapPayment ? ["Universal Automaton", "Grizzly Bears"] : [];
        string[] returnFodder = oracle.Contains("you may return an enchantment you control", StringComparison.Ordinal)
            ? ["Glorious Anthem"] : [];
        string[] attackCompany = drive == Drive.GroupOfAttackers ? ["Hill Giant"]
            : oracle.Contains("if you control another nontoken Pirate", StringComparison.Ordinal) ? ["Universal Automaton"] : [];
        string[] bobHand = drive == Drive.OpponentCastCounter ? ["Ornithopter"] : ["Lightning Bolt", "Island", "Grizzly Bears"];
        string[] outlet = drive == Drive.Sacrifice ? ["Viscera Seer"] : [];
        string[] defenders = drive == Drive.DefenderDies ? ["Wall of Omens"] : [];
        var alice = new Seat(Hand: [.. hand], Battlefield: sourceZone == ZoneType.Battlefield
                    ? [.. Lands, "Grizzly Bears", "Mind Stone", name, .. tapFodder, .. returnFodder, .. outlet, .. attackCompany, .. defenders]
                    : [.. Lands, "Grizzly Bears", "Mind Stone", .. tapFodder, .. returnFodder],
                Graveyard: inGraveyard ? [.. Graveyard, name] : EntersTriggerLookBackInventoryTests.GraveyardFor(name, Graveyard),
                Library: library);
        // Bob holds cards (a look at or reveal of his hand has a nonland card) and has a flyer.
        var guardedExile = oracle.Contains(
            "exile target creature with toughness ", StringComparison.Ordinal);
        string[] bobBoard = guardedExile ? ["Plains", "Island", "Ornithopter", "Craw Wurm"] : ["Plains", "Island", "Ornithopter"];
        if (drive == Drive.CastTargetingSource) bobBoard = [.. bobBoard, "Ghostly Prison"];
        if (drive == Drive.PlayerTakesDamage) bobBoard = [.. bobBoard, "Hill Giant"];
        if (drive == Drive.OpponentCastTargetingYou) bobBoard = [.. bobBoard, "Mountain"];
        var bob = new Seat(Hand: bobHand, Battlefield: bobBoard,
            Library: ["Grizzly Bears", "Lightning Bolt", "Island", "Mountain"],
            Graveyard: oracle.Contains(" from that player's graveyard.", StringComparison.Ordinal) ? Graveyard : []);
        var t = drive == Drive.OwnedCommanderOnEntry
            ? LiveTable.CreateCommander(alice, "Kari Zev, Skyship Raider", bob, "Isamaru, Hound of Konda")
            : LiveTable.Create(alice, bob);
        // CR 118.3: stock the named resource before trying to observe a sacrifice offer.
        if (drive == Drive.SacrificeFood || oracle.Contains("you may sacrifice a Food.", StringComparison.Ordinal))
            t.PlaceBuilt(t.Alice, TokenFactory.CreateFood(t.Alice));
        if (oracle.Contains("you may sacrifice a Blood token.", StringComparison.Ordinal))
            t.PlaceBuilt(t.Alice, TokenFactory.CreateBlood(t.Alice));
        if (EmbeddedCardRepository.Shared.GetByName(name)?.OracleText?.Contains(
            "return target tapped creature ", StringComparison.Ordinal) == true)
            ((Permanent)t.In(t.Bob, ZoneType.Battlefield, "Ornithopter")).Tap();
        var commander = drive == Drive.OwnedCommanderOnEntry ? t.Alice.Zones.Command.GetCards().Single() : null;
        var card = t.In(t.Alice, sourceZone, name);
        var bears = t.Alice.Zones.Battlefield.GetCards().First(c => c.Name == "Grizzly Bears");
        var stone = t.Alice.Zones.Battlefield.GetCards().First(c => c.Name == "Mind Stone");
        ICard H(string n) => t.In(t.Alice, ZoneType.Hand, n);

        var resolved = false;
        var asks = new List<string>();
        bool Mine(object? o) => o is ITriggeredAbility { Source: ICard src }
            && (inGraveyard ? ReferenceEquals(src, card) : src.Name == name);
        t.Facade.EventBus.Subscribe<StackObjectResolvedEvent>(e => { if (Mine(e.StackObject)) resolved = true; });
        t.Observe = p =>
        {
            if (p.PlayerId != t.Alice.Id || !IsAQuestion(p) || !Mine(t.Facade.LiveStack.CurrentlyResolving)) return;
            if (inGraveyard && (p.YesNoView is not { } offer
                || offer.SourceCardName != name || !offer.Question.StartsWith($"{name}: pay {{R}}", StringComparison.Ordinal))) return;
            if (drive == Drive.ChosenTypeLibrary && (!p.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand))
                || p.Candidates?.Count != 1)) return;
            if (commander is not null && (p.ChoiceView is not { Kind: "PickOne", Min: 0 }
                || p.ChoiceOptions is not { Count: 1 } choices || choices[0].Id != commander.InstanceId)) return;
            lock (asks) asks.Add(string.Join("/", p.ExpectedKinds));
        };

        void StackLibrary()
        {
            var lib = t.Alice.Zones.Library;
            var placed = new HashSet<ICard>();
            for (var i = 0; i < library.Length; i++)
            {
                var c = lib.GetCards().FirstOrDefault(x => x.Name == library[i] && !placed.Contains(x));
                if (c is null) continue;
                placed.Add(c);
                lib.RemoveCard(c);
                lib.InsertCardAt(i, c);
            }
        }

        var steps = new List<Func<GameCommand?>>();
        switch (drive)
        {
            case Drive.StationAttack:
                using (t.Facade.Game.EnterScope())
                {
                    var source = (Permanent)card;
                    source.Counters.Add(CounterType.Charge, stationAt!.Value);
                    source.ClearSummoningSickness();
                    source.IsEffectivelyCreature().Should().BeTrue();
                }
                t.Attack.Add(card.InstanceId);
                break;
            case Drive.Cast:
            case Drive.BeholdDragonOnEntry:
            case Drive.OwnedCommanderOnEntry:
                steps.Add(() => { StackLibrary(); return isLand ? new PlayLandCommand(card.InstanceId) : LiveTable.Cast(card); });
                break;
            case Drive.LinkedExileHit:
                t.KeepOpeningHands = true;
                steps.Add(() => { StackLibrary(); return LiveTable.Cast(card); });
                t.AttackAnswer = prompt => prompt.PlayerId == t.Alice.Id
                    && card is Permanent { Zone: ZoneType.Battlefield, HasSummoningSickness: false }
                    ? new DeclareAttackersCommand([new(card.InstanceId, t.Bob.Id)]) : null;
                break;
            case Drive.ChosenTypeLibrary:
                t.KeepOpeningHands = true;
                t.ChoiceAnswer = p => p.ChoiceOptions?.SingleOrDefault(option => option.Label == "Bear") is { } bear
                    ? new ChoiceCommand(p.ChoiceView!.Kind, [bear.Id]) : null;
                steps.Add(() => { StackLibrary(); return LiveTable.Cast(card); });
                break;
            case Drive.Dies:
                t.PreferTargets.Add(card.InstanceId);
                steps.Add(() => { StackLibrary(); return LiveTable.Cast(H("Vindicate")); });
                break;
            case Drive.OtherDies:
                t.PreferTargets.Add(stone.InstanceId);
                t.PreferTargets.Add(bears.InstanceId);
                steps.Add(() => { StackLibrary(); return LiveTable.Cast(H("Vindicate")); });
                break;
            case Drive.DefenderDies:
            case Drive.OpponentArtifactDies:
                var witness = drive == Drive.DefenderDies
                    ? t.In(t.Alice, ZoneType.Battlefield, "Wall of Omens") : t.In(t.Bob, ZoneType.Battlefield, "Ornithopter");
                t.PreferTargets.Add(witness.InstanceId);
                steps.Add(() => { StackLibrary(); return LiveTable.Cast(H("Vindicate")); });
                break;
            case Drive.SelfHit:
                // CR 508.1a: put the source in combat, including a Vehicle or Spacecraft that needs a creature effect.
                if (card is Permanent attacker && !attacker.IsEffectivelyCreature())
                    using (t.Facade.Game.EnterScope())
                        TypeEffects.RegisterLandAnimation(t.Facade.Game.Services.Effects, attacker, null, 2, 4, grantsHaste: true);
                t.Attack.Add(card.InstanceId);
                break;
            case Drive.RevealOddOnAttack:
            case Drive.Battlefield:
                // A land, an instant, a creature that is also an artifact, an
                // artifact; then an attack with everything that can.
                steps.Add(() => { StackLibrary(); return new PlayLandCommand(H("Mountain").InstanceId); });
                if (ownCast is not null) steps.Add(() => LiveTable.Cast(H(ownCast)));
                if (needsLifeChange) steps.Add(() => LiveTable.Cast(H("Sacred Nectar")));
                steps.Add(() => LiveTable.Cast(H("Lightning Bolt")));
                steps.Add(() => LiveTable.Cast(H("Memnite")));
                steps.Add(() => LiveTable.Cast(H("Mind Stone")));
                if (card is Creature) t.Attack.Add(card.InstanceId);
                t.Attack.Add(bears.InstanceId);
                break;
            case Drive.GroupOfAttackers:
                t.Attack.Add(t.In(t.Alice, ZoneType.Battlefield, "Hill Giant").InstanceId);
                goto case Drive.LoneAttacker;
            case Drive.LoneAttacker:
                t.Attack.Add(bears.InstanceId);
                break;
            case Drive.OpponentAttacks:
                var flyer = t.In(t.Bob, ZoneType.Battlefield, "Ornithopter");
                t.BobAttacks.Add((flyer.InstanceId, () => t.Alice.Id));
                break;
            case Drive.PlayerTakesDamage:
                t.BobAttacks.Add((t.In(t.Bob, ZoneType.Battlefield, "Hill Giant").InstanceId, () => t.Alice.Id));
                break;
            case Drive.EnchantedHit:
                ((Permanent)bears).ClearSummoningSickness();
                if (oracle.Contains("return target creature card from your graveyard", StringComparison.Ordinal))
                    t.PreferTargets.Add(t.In(t.Alice, ZoneType.Graveyard, "Grizzly Bears").InstanceId);
                using (t.Facade.Game.EnterScope()) ((Permanent)card).AttachTo((Permanent)bears);
                t.Attack.Add(bears.InstanceId);
                break;
            case Drive.EquippedAttack:
            case Drive.EquippedHit:
                ((Permanent)bears).ClearSummoningSickness();
                t.Attack.Add(bears.InstanceId);
                t.PreferTargets.Add(bears.InstanceId);
                if (drive == Drive.EquippedHit)
                    t.PreferTargets.Add(t.In(t.Alice, ZoneType.Graveyard, "Grizzly Bears").InstanceId);
                var equip = ((Permanent)card).Abilities.OfType<EquipActivatedAbility>().Single();
                steps.Add(() => new ActivateAbilityCommand(card.InstanceId, equip.Id));
                break;
            case Drive.CastTargetingSource:
                t.TargetOrder.Enqueue(card.InstanceId);
                steps.Add(() => LiveTable.Cast(H("Giant Growth")));
                break;
            case Drive.RetargetSecondCast:
                // CR 707.10c: the second spell supplies a target slot for the copy's resolution choice.
                t.PreferTargets.Add(t.Bob.Id);
                steps.Add(() => LiveTable.Cast(H("Memnite")));
                steps.Add(() => LiveTable.Cast(H("Lightning Bolt")));
                break;
            case Drive.FirstInstantOrSorcery:
                t.PreferTargets.Add(t.Bob.Id);
                steps.Add(() => LiveTable.Cast(H("Lightning Strike")));
                break;
            case Drive.LifeGain:
                steps.Add(() => LiveTable.Cast(H("Sacred Nectar")));
                break;
            case Drive.Draw:
                steps.Add(() => LiveTable.Cast(H("Opt")));
                break;
            case Drive.ActionCompleted:
                steps.Add(() => LiveTable.Cast(H(ownCast!)));
                break;
            case Drive.SnowEnters:
                steps.Add(() => new PlayLandCommand(H("Snow-Covered Island").InstanceId));
                break;
            case Drive.TokenBatchEnters:
                steps.Add(() => LiveTable.Cast(H("Raise the Alarm")));
                break;
            case Drive.SacrificeFood:
                var food = t.Alice.Zones.Battlefield.CardsView.Single(item => item.Name == "Food");
                var eat = Assert.Single(food.Abilities.OfType<IActivatedAbility>());
                steps.Add(() => { StackLibrary(); return new ActivateAbilityCommand(food.InstanceId, eat.Id); });
                break;
            case Drive.Sacrifice:
                var seer = t.In(t.Alice, ZoneType.Battlefield, "Viscera Seer");
                var sacrifice = Assert.Single(seer.Abilities.OfType<IActivatedAbility>());
                t.PreferNames.Add(bears.Name);
                steps.Add(() => new ActivateAbilityCommand(seer.InstanceId, sacrifice.Id));
                break;
            case Drive.EquipmentEnters:
                steps.Add(() => { StackLibrary(); return LiveTable.Cast(H("Bonesplitter")); });
                break;
            case Drive.EnchantmentEnters:
                steps.Add(() => { StackLibrary(); return LiveTable.Cast(H("Ghostly Prison")); });
                break;
            case Drive.DragonEntersWithGraveyardSource:
            case Drive.DragonEntersWithBattlefieldSource:
                steps.Add(() => LiveTable.Cast(H("Dragon Whelp")));
                break;
        }

        if (drive is Drive.OpponentCastCounter or Drive.OpponentCastTargetingYou)
        {
            var spell = t.In(t.Bob, ZoneType.Hand, drive == Drive.OpponentCastCounter ? "Ornithopter" : "Lightning Bolt");
            if (drive == Drive.OpponentCastTargetingYou) t.TargetOrder.Enqueue(t.Alice.Id);
            var cast = false;
            await t.RunAsync(_ => null, p =>
            {
                if (cast || p.LegalActions?.CastableCardIds.Contains(spell.InstanceId) != true) return null;
                cast = true;
                return LiveTable.Cast(spell);
            }, firstPlayerSlot: 1);
        }
        else if (drive == Drive.OpponentPlaysLand)
        {
            var land = t.In(t.Bob, ZoneType.Hand, "Island");
            var played = false;
            await t.RunAsync(_ => null, p =>
            {
                if (played || p.LegalActions?.PlayableLandIds.Contains(land.InstanceId) != true) return null;
                played = true;
                return new PlayLandCommand(land.InstanceId);
            }, firstPlayerSlot: 1);
        }
        else if (drive is Drive.OpponentAttacks or Drive.PlayerTakesDamage)
        {
            await t.RunAsync(_ => null, maxTurns: 1, firstPlayerSlot: 1);
        }
        else if (drive == Drive.RaidEntry)
        {
            // CR 508.6, 603.4: declare the attacker before casting the creature whose entry checks for Raid.
            t.Attack.Add(bears.InstanceId);
            var cast = false;
            await t.RunAsync(prompt =>
            {
                if (cast || !t.AliceTurn || t.Facade.CurrentPhase != StepStateType.PostCombatMain
                    || prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) != true) return null;
                cast = true;
                StackLibrary();
                return LiveTable.Cast(card);
            }, maxTurns: 1);
            t.Problems.Should().BeEmpty();
            resolved.Should().BeTrue("the creature entered after an attack and its Raid ability resolved");
        }
        else
            await t.RunAsync(t.InMain([.. steps]), maxTurns: drive is Drive.Battlefield or Drive.RevealOddOnAttack or Drive.SelfHit or Drive.LinkedExileHit or Drive.ChosenTypeLibrary ? 3 : 1);
        if (drive is Drive.CastTargetingSource or Drive.OpponentCastTargetingYou)
        {
            t.Problems.Should().BeEmpty();
            resolved.Should().BeTrue("the announced target must fire the trigger");
            var question = lookWitness is null ? nameof(ChooseYesNoCommand) : nameof(ChooseLibraryPickCommand);
            asks.Should().ContainSingle(ask => ask.Contains(question, StringComparison.Ordinal), name);
        }
        if (drive == Drive.PlayerTakesDamage)
        {
            t.Problems.Should().BeEmpty();
            resolved.Should().BeTrue("damage to the controller must fire the trigger");
            asks.Should().ContainSingle(ask => ask.Contains(nameof(ChooseYesNoCommand), StringComparison.Ordinal), name);
        }
        if (drive == Drive.EquippedHit)
        {
            t.Problems.Should().BeEmpty();
            resolved.Should().BeTrue("combat damage by the equipped creature must fire the trigger");
            asks.Should().ContainSingle(ask => ask.Contains(nameof(ChooseYesNoCommand), StringComparison.Ordinal));
        }
        if (drive == Drive.LinkedExileHit)
        {
            t.Problems.Should().BeEmpty();
            asks.Should().ContainSingle(ask => ask.Contains(nameof(ChooseModeCommand), StringComparison.Ordinal),
                "the combat hit must offer both linked cards in one choice");
        }
        if (inGraveyard)
        {
            t.Problems.Should().BeEmpty();
            resolved.Should().BeTrue("the Dragon must make the graveyard ability resolve");
            asks.Should().ContainSingle("the resolving graveyard ability should offer its red mana payment once");
            card.Zone.Should().Be(ZoneType.Hand, "accepting the resolution payment returns the original graveyard card");
        }
        if (drive == Drive.ChosenTypeLibrary)
        {
            t.Problems.Should().BeEmpty();
            CreatureTypes.ChosenFor(card).Should().Be("Bear");
            resolved.Should().BeTrue("the chosen-type upkeep ability should resolve");
            asks.Should().ContainSingle("a matching card should offer one optional reveal");
        }
        if (drive == Drive.OwnedCommanderOnEntry)
        {
            t.Problems.Should().BeEmpty();
            resolved.Should().BeTrue("casting the source must resolve its entry trigger");
            asks.Should().ContainSingle("an owned commander in the command zone must be offered once");
        }
        if (drive == Drive.StationAttack)
        {
            t.Problems.Should().BeEmpty();
            resolved.Should().BeTrue("the station trigger must resolve after its source attacks");
            asks.Should().ContainSingle("the optional instruction asks while the station trigger is resolving");
        }
        return new Measure(resolved, asks.Count > 0, string.Join(" / ", t.Problems).Replace('\t', ' ').Replace('\n', ' '), string.Join(",", asks.Distinct()));
    }

    [Fact]
    public async Task ATokenBatchOffersAnOptionalDraw()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Mister Fantastic, Reed Richards")!;
        var line = Assert.Single(MayLines(card));
        var drive = DriveFor(line);
        Assert.Equal(Drive.TokenBatchEnters, drive);
        var measure = await Play(card.Name, drive, card.TypeLine, ownCast: null, tapPayment: false, stationAt: null);
        Assert.True(measure.Resolved, measure.Problems);
        Assert.True(measure.Asked, measure.Problems);
    }

    [Fact]
    [Trait("ReleaseCohortFiltered", "MAJIK_UPDATE_TRIGGERED_MAY_INVENTORY")]
    public async Task EveryTriggeredYouMay_AsksItsControllerAsItResolves()
    {
        var filter = CardFilter.ForReleaseInventory();
        var repo = new EmbeddedCardRepository();
        var rows = new List<string>();
        var notAsked = new List<string>();
        var measured = await GuardSweep.SelectAsync(filter.Of(Candidates(), candidate => candidate.Name), async candidate =>
        {
            var (name, line) = candidate;
            if (line.StartsWith("permission:", StringComparison.Ordinal)) return (name, line, verdict: "permission", drive: Drive.Unmeasured, problems: "");
            if (CounterThenCastInventoryGame.Applies(name))
            {
                var result = await CounterThenCastInventoryGame.Play(name, bounceSource: false);
                return (name, line, verdict: result.Asked ? "asks" : "not-asked", drive: Drive.Cast, problems: "");
            }
            if (DungeonRulesInAGameTests.IsGraveyardCompletion(line))
            {
                using var game = new TestGame();
                await DungeonRulesInAGameTests.PlayGraveyardReturn(game, game.Alice, name, accepts: true);
                return (name, line, verdict: "asks", drive: Drive.Battlefield, problems: "");
            }
            var card = repo.GetByName(name)!;
            var optionalObservation = await BlockChangePrintedGame.Asked(card, line)
                ?? await NamedOptionalSearchInventoryGame.Asked(card, line)
                ?? await KickedCastRewardInAGameTests.Asked(card, line)
                ?? await GainLifeInstructionGame.Asked(card, line)
                ?? await EventCounterGames.Asked(card, line)
                ?? await WatchedDeathInAGameTests.AskedAfterDamage(card, line)
                ?? await WatchedDeathInAGameTests.AskedToSetBaseSize(card, line)
                ?? await AttachSourceInstructionGame.Asked(card, line)
                ?? await EquipmentTokenInstructionGame.Asked(card, line)
                ?? await MillThenTakeInstructionGame.AskedAfterAttack(card, line);
            if (optionalObservation is null && line.Contains(" deals damage to ", StringComparison.Ordinal)
                && PrintedLines.Of(card).FirstOrDefault(printed => WithoutReminder(SelfAsThis(card, printed.Text)) == line) is { } damage)
                optionalObservation = await WatchedDamagePrintedGames.AskedAfterPlayerHit(card, damage.Text);
            if (optionalObservation is { } asked)
                return (name, line, verdict: asked ? "asks" : "not-asked", drive: Drive.Battlefield, problems: "");
            var stationAt = StationAttackAt(card, line);
            var drive = stationAt is not null ? Drive.StationAttack : DriveFor(line);
            if (drive == Drive.Unmeasured && line.EndsWith(" you control deals combat damage to a player, you may draw a card.", StringComparison.Ordinal)
                && NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0] is { } face
                && face.Abilities.OfType<TriggeredAbilityDef>().Any(frame => frame is
                    { Optional: true, When: TriggerDef.YourCreatureSubtypeHitsAPlayer(var subtype), Effect: EffectDef.Draw }
                    && face.Printed.Subtypes.Contains(subtype))) drive = Drive.SelfHit;
            if (drive == Drive.Unmeasured) return (name, line, verdict: "unmeasured", drive, problems: "");
            var tapPayment = Regex.IsMatch(line, @"\byou may tap (?:X|[a-z ]+) untapped [^.]+ you control\. If you do,");
            var m = await Play(name, drive, card.TypeLine, OwnCastFor(line), tapPayment, stationAt);
            return (name, line, verdict: !m.Resolved ? "unmeasured" : m.Asked ? "asks" : "not-asked", drive, problems: m.Problems);
        });
        foreach (var (name, line, verdict, drive, problems) in measured)
        {
            if (verdict == "not-asked")
            {
                notAsked.Add(name);
                _out.WriteLine($"{name}: not asked ({drive}){(problems.Length > 0 ? " problems: " + problems : "")}\n  {line}");
            }
            rows.Add($"{name}\t{verdict}");
        }

        var path = Path.Combine(TestsRoot(), "DeckCardBehaviour", "triggered-may-inventory.tsv");
        _out.WriteLine(string.Join("\n", rows.GroupBy(r => r.Split('\t')[1]).Select(g => $"{g.Key}: {g.Count()}")));
        notAsked.Except(NotAskedKnown.Keys).Should().BeEmpty(
            "a triggered \"you may\" is the controller's choice as the ability resolves (CR 603.5, 608.2d); list a card in NotAskedKnown with its item only if it cannot ask yet");
        NotAskedKnown.Keys.Where(filter.Lists).Except(notAsked).Should().BeEmpty("a listed card now asks: remove its entry (shrink-only)");
        ExceptionInventory.ShouldList(path, "# card\tverdict, only where it is not asks (#4370; MAJIK_UPDATE_TRIGGERED_MAY_INVENTORY=1)", "asks", rows, 181,
            update: Environment.GetEnvironmentVariable("MAJIK_UPDATE_TRIGGERED_MAY_INVENTORY") == "1",
            $"the checked-in inventory lists every card whose verdict is not \"asks\"; {GeneratedTables.HowToRegenerate("maytriggers")}", filter, preserveOtherCards: true);
    }

    [Theory]
    [InlineData("When this creature dies, reveal the top card of your library. You may put that card onto the battlefield if it's a permanent card with mana value 3 or less.", false)]
    [InlineData("When this creature enters, exile the top card of your library. Until end of turn, you may play that card.", true)]
    [InlineData("Whenever equipped creature deals combat damage to a player, exile the top two cards of your library. You may play those cards this turn. You may play an additional land this turn.", true)]
    [InlineData("Whenever this creature attacks, exile up to one target instant or sorcery card from your graveyard. Copy it. You may cast the copy.", false)]
    [InlineData("Whenever you cast a spell, you may pay {1}. If you do, this enchantment deals 1 damage to target player or planeswalker.", false)]
    public void APermissionToPlayLater_IsNotAChoiceAtResolution(string line, bool permission) =>
        IsPermissionOnly(line).Should().Be(permission);

    private static string TestsRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.Core.Api.Tests.csproj"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Majik.Core.Api.Tests project root not found");
    }
}
