using Majik.TestSupport;
using Majik.Core.Api.Dtos;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #3998 — an enters ability triggers at the event and resolves even if its
/// source has left the battlefield by then (CR 603.6a, 603.10; the ability
/// exists independently of its source, CR 113.7a). Every implemented
/// permanent with a "When this ... enters" ability is cast in a real game
/// twice: once as is, and once with the permanent returned to its owner's
/// hand by Alice's Boomerang, cast while its enters ability waits on the
/// stack (#4089: a real game action, not a test-only zone move). Both players
/// hold cards, have real cards in their libraries and in their graveyards, and
/// have a creature, an artifact and an enchantment, so an ability that
/// discards, mills, reveals, returns or exiles has something to act on. What
/// the ability does beyond the permanent itself must be the same both times.
/// Pay the linked price in both casts when the entry checks kicker or bargain
/// (CR 400.7d, 603.4, 702.33e, 702.166b).
/// <para>
/// The verdicts that are not "kept" are checked in as <c>enters-trigger-inventory.tsv</c>
/// (regenerate with <c>MAJIK_UPDATE_ENTERS_INVENTORY=1</c>). Verdicts: "kept"
/// (the same both times), "no-effect" (the ability changed nothing beyond the
/// permanent here), "source-condition" (the source left and its intervening-if condition failed, CR 603.4),
/// "source-attachment" (the original source must be present for the move, CR 400.7, 701.3),
/// "duration" (the source left before its linked duration
/// could start, CR 610.3b, 611.2b), "duration-exiled" (fails, #4120), "unmeasured" (the
/// card was not cast, or Boomerang could not return it), "differs" and "lost". "lost" fails unless listed (shrink-only).
/// </para>
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class EntersTriggerLookBackInventoryTests
{
    private readonly ITestOutputHelper _out;
    public EntersTriggerLookBackInventoryTests(ITestOutputHelper output) => _out = output;

    /// <summary>Cards whose enters ability may still be lost when the
    /// permanent leaves at once. Shrink-only; each names its item.</summary>
    private static readonly Dictionary<string, string> LostAllowed = new(StringComparer.Ordinal)
    {
        ["Bishop of the Bloodstained"] = "correct: the Vampires you control are counted as it resolves, without the Bishop (CR 608.2h)",
        ["Champion of Dusk"] = "correct: the Vampires you control are counted as it resolves, without the Champion (CR 608.2h)",
        ["Cursed Courtier"] = "correct: a Role token attached to a creature that has left is not created (CR 303.4i)",
        ["Dragonhawk, Fate's Tempest"] = "correct: the creatures with power 4 or greater are counted as it resolves, without Dragonhawk (CR 608.2h); the table has no other",
        ["Fanatic of Mogis"] = "correct: devotion is counted as it resolves, without the Fanatic (CR 608.2h); the table has no other red permanent",
        ["Gray Merchant of Asphodel"] = "correct: devotion is counted as it resolves, without the Merchant (CR 608.2h); the table has no other black permanent",
        ["Kessig Malcontents"] = "correct: the Humans you control are counted as it resolves (CR 608.2h)",
        ["Northern Air Temple"] = "correct: the Shrines you control are counted as it resolves, without the Temple (CR 608.2h)",
        ["Opportunistic Dragon"] = "correct: \"for as long as this creature remains on the battlefield\" has ended before it could begin, so nothing changes, control included (CR 611.2b)",
        ["Shaman of the Pack"] = "correct: the Elves you control are counted as it resolves (CR 608.2h)",
        ["Swordsman's Steel"] = "correct: the Equipment you control are counted as it resolves, without the Steel (CR 608.2h)",
        ["The Spirit Oasis"] = "correct: the Shrines you control are counted as it resolves, without the Oasis (CR 608.2h); the table has no other",
        ["Unassuming Sage"] = "correct: a Role token attached to a creature that has left is not created (CR 303.4i)",
        ["Wicked Wolf"] = "correct: a fight with a creature that has left deals no damage (CR 701.12b)",
    };

    private static readonly string[] Lands =
    [
        "Plains", "Plains", "Plains", "Plains", "Island", "Island", "Island", "Island",
        "Swamp", "Swamp", "Swamp", "Swamp", "Mountain", "Mountain", "Mountain", "Mountain",
        "Forest", "Forest", "Forest", "Forest", "Wastes", "Wastes", "Wastes", "Wastes",
        // Room for an eight-mana card and Boomerang.
        "Island", "Snow-Covered Island", "Wastes", "Wastes", "Wastes", "Wastes",
    ];

    /// <summary>Something on each side for an enters ability to act on.</summary>
    private static readonly string[] Board = ["Grizzly Bears", "Mind Stone", "Ghostly Prison"];

    /// <summary>Cards in hand (beyond Alice's card and her Boomerang), in each
    /// graveyard and on top of each library.</summary>
    private static readonly string[] Hand = ["Grizzly Bears", "Lightning Bolt", "Island"];
    private static readonly string[] Graveyard = ["Grizzly Bears", "Lightning Bolt", "Mind Stone", "Island"];
    private static readonly string[] Library =
        ["Grizzly Bears", "Lightning Bolt", "Mind Stone", "Island", "Ghostly Prison", "Grizzly Bears", "Swamp", "Counterspell"];

    // Without a card its words name, "return target ... card from your graveyard" is never put on the stack
    // (CR 603.3d) and nothing is measured: one of each, beside the shared graveyard.
    private static readonly string[] ToReturn =
        ["Divination", "Opt", "Lava Spike", "Ornithopter", "Phyrexian Arena", "White Knight", "Cateran Brute",
         "Tombstone, Career Criminal"];

    internal static string[] GraveyardFor(string name, string[] shared)
    {
        var text = EmbeddedCardRepository.Shared.GetByName(name)?.OracleText ?? "";
        if (ReturnsFromGraveyard.IsMatch(text)) shared = [.. shared, .. ToReturn];
        // CR 603.4: make the Desert arm true before the card enters.
        return text.Contains("there is a Desert card in your graveyard", StringComparison.Ordinal)
            ? [.. shared, "Sunscorched Desert"] : shared;
    }

    private static readonly Regex ReturnsFromGraveyard = new(
        @"(?:return|put)[^.\n]*\btarget\b[^.\n]*\bfrom your graveyard\b", RegexOptions.IgnoreCase);

    private const string Bounce = "Boomerang";

    private static readonly Regex EntersSelf = new(
        @"^When(?:ever)?\s+(?:~|this\s+[a-z]+(?:\s+[a-z]+)?)\s+enters\b", RegexOptions.IgnoreCase | RegexOptions.Multiline);

    private static readonly Regex KickedEntry = new(EntersSelf +
        @", if (?:it|he|she) was kicked(?: twice| with its (?:\{[^}]+\})+ kicker)?,", EntersSelf.Options);
    private static readonly Regex EntryTapsGroup = new(EntersSelf + @"[^\r\n]*\btap (?:all|each) ", EntersSelf.Options);
    private static readonly Regex EntryTapsHost = new(EntersSelf + @",(?: if [^,\r\n]+,)? tap enchanted (?:creature|permanent)(?:\.|, then )", EntersSelf.Options);
    private static readonly Regex EntrySuspects = new(EntersSelf
        + @"[^\r\n]*\b(?:suspect |all suspected creatures are no longer suspected\.)[^\r\n]*", EntersSelf.Options);
    private static readonly Regex EntryGoads = new(EntersSelf + @"[^\r\n]*\bgoad [^\r\n]*", EntersSelf.Options);
    private static readonly Regex EntryDestroysFlier = new(EntersSelf + @", destroy target creature with flying\.", EntersSelf.Options);

    public static IEnumerable<string> Candidates()
    {
        var repo = new EmbeddedCardRepository();
        return repo.SearchWithRules(limit: 100_000)
            .Where(e => !e.TypeLine.Contains("Instant", StringComparison.Ordinal)
                && !e.TypeLine.Contains("Sorcery", StringComparison.Ordinal)
                && !e.TypeLine.Contains("Land", StringComparison.Ordinal)
                && !e.Name.Contains("//", StringComparison.Ordinal)
                && e.OracleText is { } text
                && EntersSelf.IsMatch(SelfAsTilde(e.Name, text)))
            .Select(e => e.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal);
    }

    private static string SelfAsTilde(string name, string text)
    {
        var shortName = name.Split(',')[0];
        return text.Replace(name, "~").Replace(shortName, "~");
    }

    private static bool GoadsWhileControlled(string name, string text) =>
        text.Contains(" goaded for as long as you control ", StringComparison.Ordinal)
        && Regex.IsMatch(SelfAsTilde(name, text), @" goaded for as long as you control (?:~|this creature)\.");

    private static bool HasOnlySourcePresenceEntryConditions(string name)
    {
        if (NamedCardFactory.DeclaredDefinitionOf(name)?.Faces is not [var face]) return false;
        var entries = face.Abilities.OfType<TriggeredAbilityDef>().Where(frame => frame.When is TriggerDef.EntersSelf).ToArray();
        return entries.Length > 0 && entries.All(frame => frame.If is ConditionDef.SourceInZone { Zone: ZoneType.Battlefield });
    }

    private static bool IsDuration(string name)
    {
        var text = new EmbeddedCardRepository().GetByName(name)?.OracleText ?? "";
        return GoadsWhileControlled(name, text)
            || NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Abilities.OfType<TriggeredAbilityDef>().Any(frame =>
                frame is { When: TriggerDef.EntersSelf, Effect: EffectDef.BecomeForm { Duration: DurationDef.Conditional form } }
                && form.Conditions.Any(term => term is { Object: DurationObject.Source, State: DurationState.OnBattlefield })) == true
            || Regex.IsMatch(SelfAsTilde(name, text), @"gain control of [^.]+ for as long as (?:you control (?:~|this creature)|(?:~|this creature) remains on the battlefield)\.")
            || Regex.IsMatch(SelfAsTilde(name, text), @"until\s+(?:~|this\s+[a-z]+)\s+leaves\s+the\s+battlefield", RegexOptions.IgnoreCase);
    }

    /// <summary>Everything a resolving ability can change, except the
    /// permanent itself.</summary>
    private static string Snapshot(LiveTable t, ICard self, bool trackCreatureState, bool trackGoad, bool trackGroupTap,
        bool tapsOwnLands, bool trackHexproof, bool trackDetain, bool trackSuspect, Permanent? auraHost, int privateLooks,
        int searches, Permanent? colorTarget, Permanent? mustBeBlocked)
    {
        static string CreatureState(Permanent permanent)
        {
            // Land taps also pay for Boomerang. Record the nonland taps and
            // combat changes from the entry triggers before leaving main.
            var tapped = permanent.HasType(CardType.Land) ? "" : $":{permanent.IsTapped}";
            if (!permanent.IsEffectivelyCreature()) return tapped;
            var abilities = string.Join(",", permanent.ActiveEffects!.EffectiveKeywords(permanent).Order(StringComparer.Ordinal));
            return $"{tapped}:{permanent.GetEffectivePower()}/{permanent.GetEffectiveToughness()}:{permanent.MarkedDamage}:{abilities}";
        }

        string PermanentState(Permanent permanent)
        {
            var counters = string.Concat(permanent.Counters.All.Where(pair => pair.Value > 0)
                .Select(pair => $"[{pair.Key}{pair.Value}]"));
            var changes = trackCreatureState && !ReferenceEquals(permanent, auraHost) ? CreatureState(permanent) : "";
            var goad = trackGoad ? $":goad={Game.Game.GoadersOf(permanent)}" : "";
            // Ignore Alice's mana payments, except when the effect taps all her lands in both games.
            var tap = trackGroupTap && (tapsOwnLands || permanent.Controller == t.Bob || !permanent.HasType(CardType.Land))
                ? $":tapped={permanent.IsTapped}" : "";
            var hexproof = trackHexproof ? $":hexproof={permanent.HasEffectiveKeyword("Hexproof")}" : "";
            var detain = trackDetain ? $":activation-ban={t.Facade.Game.Services.Effects.HasActivationRestriction(permanent)}" : "";
            var suspect = trackSuspect ? $":suspected={permanent.IsSuspected}" : "";
            var colors = ReferenceEquals(permanent, colorTarget)
                ? $":colors={string.Join(",", CurrentCharacteristics.Colors(permanent).Order())}" : "";
            return $"{permanent.Name}{counters}{changes}{goad}{tap}{hexproof}{detain}{suspect}{colors}";
        }

        string Side(Player p)
        {
            string Names(ZoneType z) => string.Join(",", p.Zones.GetZone(z).GetCards()
                .Where(c => !ReferenceEquals(c, self) && c.Name != Bounce)
                .Select(c => c is Permanent perm && z == ZoneType.Battlefield
                    ? PermanentState(perm)
                    : c.Name)
                .OrderBy(n => n, StringComparer.Ordinal));
            var hand = p.Zones.Hand.GetCards().Count(c => !ReferenceEquals(c, self) && c.Name != Bounce);
            var library = p.Zones.Library.GetCards().Count();
            var skippedTurns = t.Facade.Game.Services.ExtraTurns.SkipsScheduledFor(p);
            // CR 701.54a-b: a temptation changes no zone or life total either.
            var ring = p.Ring is { } emblem ? $"; tempted {emblem.TemptCount}" : "";
            return $"life {p.LifeTotal}; energy {p.EnergyCounters}; hand {hand} {Names(ZoneType.Hand)}; library {library}; battlefield {Names(ZoneType.Battlefield)}; graveyard {Names(ZoneType.Graveyard)}; exile {Names(ZoneType.Exile)}; turns skipped {skippedTurns}{ring}";
        }
        // CR 509.1c. The continuous requirement changes which blocker declarations are legal.
        var blocks = mustBeBlocked is null ? 0 : new BlockRequest(t.Bob, [mustBeBlocked],
            [(Permanent)t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears")], t.Facade.Game.Services.Effects,
            t.Facade.Game.Services.AttackRestrictions).RequirementsToObey;
        // CR 726.1, 726.3. Becoming the monarch changes no zone or life total. Compare seats across games.
        return $"{Side(t.Alice)} | {Side(t.Bob)} | monarch {t.Facade.Game.Monarch?.Name} | scries {t.Prompts.Count(p => p.ScryView is { Count: > 0 })} | private looks {privateLooks} | library searches {searches} | required blocks {blocks}";
    }

    private static bool AttachesOnEntry(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.EntersSelf
        && (frame.Effect is EffectDef.MayPay paid ? paid.Then : frame.Effect)
            is EffectDef.AttachSource or EffectDef.CreateCreatureTokens { Attachment: not null };

    private static async Task<(bool Cast, string Before, string After, string Problems, bool NewlyExiled, bool Attached)> Play(
        string name, bool leaveAtOnce, CardDefinition? definition = null)
    {
        if (CounterThenCastInventoryGame.Applies(name))
        {
            var result = await CounterThenCastInventoryGame.Play(name, leaveAtOnce);
            return (true, ZoneType.Hand.ToString(), result.Destination.ToString(), "", result.Destination == ZoneType.Exile, false);
        }
        if (await CounterStackEffectGame.PlayForInventory(name, leaveAtOnce) is { } countered)
            return (true, "waiting", countered ? "countered" : "waiting", "", false, false);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var oracle = SelfAsTilde(name, row.OracleText ?? "");
        // CR 603.2, 603.6a. Measure the entry before a separate trigger reacts to its draw or discard.
        var triggers = NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Abilities.OfType<TriggeredAbilityDef>().ToArray() ?? [];
        var targetsOutsideHost = triggers.Any(frame => frame.When is TriggerDef.EntersSelf
            && frame.Targets.Any(target => target.Description.Contains(" other than enchanted creature", StringComparison.Ordinal)));
        var entryEffects = triggers
            .Where(frame => frame.When is TriggerDef.EntersSelf or TriggerDef.EntersOrAttacksSelf or TriggerDef.EntersOrDiesSelf)
            .Select(frame => frame.Effect).ToArray();
        // CR 611.2. Choose a permanent of the other seat so gaining it changes the board.
        var gainControl = entryEffects.Any(effect => effect is EffectDef.GainControl || effect.DescribeBorrowedTarget() is not null);
        var controlTargetName = oracle.Contains("target Goat", StringComparison.Ordinal) ? "Mountain Goat"
            : oracle.Contains("gain control of target artifact", StringComparison.Ordinal) ? "Mind Stone"
            : "Grizzly Bears";
        var bolster = entryEffects.Any(effect => effect is EffectDef.KeywordAction { Action: KeywordActionKind.Bolster });
        var endure = entryEffects.Any(effect => effect is EffectDef.KeywordAction { Action: KeywordActionKind.Endure });
        var blightUnlessPaid = entryEffects.Any(effect => effect is EffectDef.MayPay
            { Otherwise: EffectDef.KeywordAction { Action: KeywordActionKind.Blight } });
        var needsCounterRecipient = bolster || blightUnlessPaid || entryEffects.Any(effect => effect is
            EffectDef.MayPay { Price: CostDef.PutCounters { Blights: true } });
        var pumpsAndGrants = triggers.Any(frame => frame is
        {
            When: TriggerDef.EntersSelf,
            Effect: EffectDef.Sequence
            {
                Steps: [EffectDef.ModifyPt { Who: Affected.Each }, EffectDef.GrantKeywords { Who: Affected.Each }],
            },
        });
        var pumpsSubtypeGroup = triggers.Any(frame => frame is
        {
            When: TriggerDef.EntersSelf,
            Effect: EffectDef.ModifyPt { Who: Affected.Each { Filter: ZoneSelector
            {
                Zone: ZoneType.Battlefield,
                Filter: ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature }, ObjectFilter.HasCardSubtype)
                    or ObjectFilter.And(ObjectFilter.HasCardSubtype, ObjectFilter.HasCardType { Type: CardType.Creature })
            } } }
        });
        var separateMill = triggers.Any(frame => frame is { When: TriggerDef.PlayerDraws, Effect: EffectDef.Mill });
        var separateDiscard = triggers.Any(frame => frame is { When: TriggerDef.EntersSelf, Effect: EffectDef.PlayersDiscard })
            && triggers.Any(frame => frame.When is TriggerDef.PlayerDiscards);
        var hasSeparateTrigger = separateMill || separateDiscard;
        var needsOpponentLifeLoss = Regex.IsMatch(oracle, EntersSelf + ", if an opponent lost life this turn,", EntersSelf.Options);
        var needsLifeGain = Regex.IsMatch(oracle, EntersSelf + ", if you gained life this turn,", EntersSelf.Options);
        var simpleDiscard = Regex.IsMatch(oracle, EntersSelf + @", (?:each player discards|discard) a card\.", EntersSelf.Options)
            || separateMill && Regex.IsMatch(oracle, EntersSelf + @", draw a card, then discard a card\.", EntersSelf.Options);
        var randomDiscard = Regex.IsMatch(oracle, EntersSelf + @", discard a card at random\.", EntersSelf.Options);
        var returnsColoredCreature = Regex.IsMatch(oracle,
            EntersSelf + @", return a blue or black creature you control to its owner's hand\.", EntersSelf.Options);
        var printedKickedEntry = row.OracleText is { } text && KickedEntry.IsMatch(SelfAsTilde(name, text));
        var bargainEntry = triggers.Any(frame => frame is
            { When: TriggerDef.EntersSelf, If: ConditionDef.SourceWasKicked { LinkedPrice: OptionalPriceKind.Bargain } });
        var suspectEntry = EntrySuspects.Match(oracle);
        var clearSuspect = suspectEntry.Value.Contains("are no longer suspected", StringComparison.Ordinal);
        var suspectsHost = suspectEntry.Value.Contains("suspect enchanted creature", StringComparison.Ordinal);
        var goadEntry = EntryGoads.Match(oracle);
        var trackGoad = goadEntry.Success || GoadsWhileControlled(name, row.OracleText ?? "");
        var trackDetain = triggers.Any(frame => frame is
            { When: TriggerDef.EntersSelf, Effect: EffectDef.KeywordAction { Action: KeywordActionKind.Detain } });
        var trackHexproof = row.OracleText?.Contains(" target creature you control gains hexproof until end of turn.",
            StringComparison.Ordinal) == true;
        var trackGroupTap = EntryTapsGroup.IsMatch(SelfAsTilde(name, row.OracleText ?? ""));
        var tapsHost = EntryTapsHost.IsMatch(SelfAsTilde(name, row.OracleText ?? ""));
        var destroysFlier = EntryDestroysFlier.IsMatch(SelfAsTilde(name, row.OracleText ?? ""));
        var damageByPower = triggers.Any(frame => frame is
            { When: TriggerDef.EntersSelf, Effect: EffectDef.DealDamage { Amount: QuantityDef.SourcePower } });
        var damagesGroup = triggers.Any(frame => frame is
            { When: TriggerDef.EntersSelf, Effect: EffectDef.DealDamage { Recipient: Affected.Each } });
        var bonusByPower = triggers.Any(frame => frame is
            { When: TriggerDef.EntersSelf, Effect: EffectDef.WhereX { Amount: QuantityDef.SourcePower } });
        var needsFlier = damageByPower && oracle.Contains("target creature with flying", StringComparison.Ordinal);
        var tapsOwnLands = trackGroupTap && row.OracleText!.Contains("tap all lands you control", StringComparison.OrdinalIgnoreCase);
        var witness = QualifiedSearchInAGameTests.LibraryWitness(name)
            ?? (NamedCardFactory.DeclaredDefinitionOf(name) is null ? null
                : QualifiedLibrarySearchObserver.LibraryWitnesses(row.OracleText ?? "").FirstOrDefault())
            ?? PrintedLines.Of(row).Select(line => LookWitness(name, line.RecordText)).FirstOrDefault(match => match is not null);
        var counters = new PutCountersOnTargetFamily();
        var needsExtraTarget = PutCountersOnTargetFamily.MayRead(row.OracleText ?? "") && PrintedLines.Of(row)
            .Any(line => counters.ParametersOf(row, line.RecordText)?.StartsWith(
                PutCountersOnTargetFamily.EntersFiltered + ";", StringComparison.Ordinal) == true);
        var attachesOnEntry = triggers.Any(AttachesOnEntry);
        var needsAnotherCreature = needsExtraTarget || attachesOnEntry || targetsOutsideHost;
        string[] board = needsAnotherCreature || pumpsSubtypeGroup
            ? [.. Lands, .. Board, "Universal Automaton"] : [.. Lands, .. Board];
        // Give this entry trigger an otherwise unchanged Soldier to receive its counter.
        if (oracle.Contains("put a +1/+1 counter on each other Soldier you control.", StringComparison.Ordinal))
            board = [.. board, "Elite Vanguard"];
        if (needsCounterRecipient) board = [.. board, "Llanowar Elves"];
        if (attachesOnEntry) board = [.. board, "Isamaru, Hound of Konda"];
        if (bargainEntry) board = [.. board, "Ornithopter"];
        string[] oppositeBoard = printedKickedEntry || destroysFlier || needsFlier ? [.. Board, "Wind Drake", .. Lands] : [.. Lands, .. Board];
        // CR 702.73a, 113.7a. Both sides keep a creature of the named subtype after the source leaves.
        if (pumpsSubtypeGroup) oppositeBoard = [.. oppositeBoard, "Universal Automaton"];
        // CR 700.8. Give a party-counting entry trigger all four roles with or without its source.
        if (PrintedLines.Of(row).Any(line => line.RecordText.Contains(" in your party", StringComparison.Ordinal)
            && EntersSelf.IsMatch(SelfAsTilde(name, line.RecordText))))
            board = [.. board, .. PartyLifeEffectGame.Members];
        // Keep enough permanents for counted damage to kill the opposing 2/2 after the source leaves (CR 608.2h).
        foreach (var line in PrintedLines.Of(row))
        {
            var entry = SelfAsTilde(name, line.RecordText);
            var comma = entry.IndexOf(", ", StringComparison.Ordinal);
            if (comma < 0 || !EntersSelf.IsMatch(entry)) continue;
            var extra = CountDamageWords.Read(entry[(comma + 2)..])?.Count.Noun switch
            {
                "creatures you control" => "Ornithopter",
                "artifacts you control" => "Sol Ring",
                _ => null,
            };
            if (extra is not null) board = [.. board, extra];
        }
        // CR 608.2h, 700.5. The 2/2 still dies with two other black symbols after the source leaves.
        if (oracle.Contains("gets -X/-X until end of turn, where X is your devotion to black", StringComparison.Ordinal))
            board = [.. board, "Walking Corpse", "Walking Corpse"];
        // CR 608.2h, 700.5. A token-making trigger still has black devotion to count after its source leaves.
        if (entryEffects.Any(effect => effect is EffectDef.CreateCreatureTokens
            { Count: QuantityDef.DevotionCount { Color: Majik.Core.ValueObjects.ManaColor.Black } }))
            board = [.. board, "Walking Corpse"];
        // CR 603.4. The condition is true when the source arrives and remains true after it leaves.
        if (gainControl && oracle.Contains("if you control two or more Gates", StringComparison.Ordinal))
            board = [.. board, "Boros Guildgate", "Izzet Guildgate"];
        if (gainControl && controlTargetName == "Mountain Goat")
            oppositeBoard = [.. oppositeBoard, controlTargetName];
        var needsBlackPermanent = Regex.IsMatch(oracle, EntersSelf + ", if you control a black permanent,", EntersSelf.Options);
        if (needsBlackPermanent) board = [.. board, "Walking Corpse"];
        foreach (var trigger in triggers)
            if (trigger is { When: TriggerDef.EntersSelf, If: ConditionDef.YouControl
                {
                    Filter: ObjectFilter.And(
                        ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature }, ObjectFilter.HasName named),
                        ObjectFilter.NotTheSource)
                } })
                board = [.. board, named.Name];
        if (row.OracleText is { } removal && (removal.Contains("exile all creatures with power ", StringComparison.Ordinal)
            || removal.Contains("exile target creature with toughness ", StringComparison.Ordinal)))
            oppositeBoard = [.. oppositeBoard, "Craw Wurm"];
        if (returnsColoredCreature) board = [.. board, "Stinkweed Imp"];
        // CR 205.4a: only basic lands stand on these boards, and this entry asks for a nonbasic one.
        if (oracle.Contains("destroy target nonbasic land", StringComparison.Ordinal)) oppositeBoard = [.. oppositeBoard, "Karakas"];
        // CR 118.3: leave the same payable group available after the source departs.
        if (oracle.Contains("sacrifice any number of creatures with total power 12 or greater", StringComparison.Ordinal))
            board = [.. board, "Ghalta, Primal Hunger"];
        if (trackGroupTap)
        {
            board = [.. board, "Isamaru, Hound of Konda", "Hill Giant"];
            oppositeBoard = [.. oppositeBoard, "Isamaru, Hound of Konda", "Hill Giant"];
        }
        string[] hand = row.OracleText?.Contains("you may behold a Dragon.", StringComparison.Ordinal) == true
            ? [name, Bounce, .. Hand, "Dragon Whelp"] : [name, Bounce, .. Hand];
        // Every opening shuffle leaves a match in the look. Keep the card it takes so the snapshot can see it.
        var library = witness is null ? Library : Enumerable.Repeat(witness, 20).ToArray();
        Seat[] seats =
        [
            new Seat(Hand: hand, Battlefield: board, Graveyard: GraveyardFor(name, Graveyard), Library: library,
                Wastes: witness is null ? 20 : 0),
            new Seat(Hand: Hand, Battlefield: oppositeBoard,
                Graveyard: Graveyard, Library: Library)
        ];
        var t = definition is null ? LiveTable.Create(seats[0], seats[1])
            : LiveTable.CreateWithDefinitions(new Dictionary<string, CardDefinition> { [name] = definition }, seats);
        // CR 113.7a, 603.6a, 603.6c. Measure the entry apart from departure and any life loss for casting Boomerang.
        if (leaveAtOnce)
            t.Facade.Game.Services.Triggers.AddAbilitySuppression(t, ability => ability is TriggeredAbility
            {
                Source: ICard card,
                Program: TriggerProgram.FrameProgram
                {
                    Frame: { When: TriggerDef.LeavesSelf }
                        or { When: TriggerDef.SpellCast { Who: TriggerPlayer.You }, Effect: EffectDef.LoseLife },
                },
            } && card.Name == name);
        t.KeepOpeningHands = witness is not null;
        // CR 701.39, 701.63, 701.68. Compare the same recipient in both games.
        // Enduring for a Spirit also leaves an observable result after the source has left.
        if (needsCounterRecipient)
            t.PreferTargets.Add(t.In(t.Alice, ZoneType.Battlefield, "Llanowar Elves").InstanceId);
        if (endure || blightUnlessPaid) t.YesNoAnswer = false;
        // CR 701.34a and 608.2c. Seed a recipient so the snapshot records proliferate in both
        // games, including when it follows another instruction of the same ability.
        if (triggers.Any(frame => frame.When is TriggerDef.EntersSelf or TriggerDef.EntersOrDiesSelf
            && (frame.Effect is EffectDef.KeywordAction { Action: KeywordActionKind.Proliferate }
                || frame.Effect is EffectDef.Instructions steps
                    && steps.Steps.Any(step => step is EffectDef.KeywordAction { Action: KeywordActionKind.Proliferate }))))
        {
            var recipient = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
            recipient.Counters.Add(CounterType.PlusOnePlusOne);
            t.ChoiceAnswer = prompt => prompt.Label?.StartsWith("Proliferate", StringComparison.Ordinal) == true
                && prompt.ChoiceOptions?.Any(option => option.Id == recipient.InstanceId) == true
                    ? new ChoiceCommand(prompt.ChoiceView!.Kind, [recipient.InstanceId]) : null;
        }
        // CR 701.25a: make a plain enters surveil visible in the snapshot used for comparison.
        t.SurveilToGraveyard = NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Abilities.Any(ability => ability is
            TriggeredAbilityDef { When: TriggerDef.EntersSelf, Effect: EffectDef.LibraryLook { Operation: LibraryOperation.Surveil } }) == true;
        var card = t.In(t.Alice, ZoneType.Hand, name);
        var kickedWay = printedKickedEntry && card is Card source ? source.PrintedKickers switch
        {
            [{ Repeatable: false }] => CastOptions.KickedId,
            [_, _] => KickerVariants.BothId,
            _ => null,
        } : null;
        var castWay = bargainEntry ? "normal-bargain" : kickedWay;
        if (bargainEntry) t.PreferTargets.Add(t.In(t.Alice, ZoneType.Battlefield, "Ornithopter").InstanceId);
        var mustBeBlocked = entryEffects.Any(effect => effect is EffectDef.RestrictCombat
            { Who: Affected.Target, Requirement.Action: DeclarationAction.BeBlocked })
            ? (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears") : null;
        if (mustBeBlocked is not null) t.TargetOrder.Enqueue(mustBeBlocked.InstanceId);
        var grantsCreatureKeyword = entryEffects.Any(effect => effect is EffectDef.GrantKeywords { Who: Affected.Target });
        var setsBaseSize = entryEffects.Any(effect => effect is EffectDef.BecomeForm { SaysBaseSize: true });
        var trackCreatureState = castWay is not null || pumpsAndGrants || grantsCreatureKeyword || damageByPower || damagesGroup
            || bonusByPower || targetsOutsideHost || setsBaseSize;
        if (setsBaseSize)
        {
            var animatesArtifact = entryEffects.Any(effect => effect is EffectDef.BecomeForm { ArtifactCreature: true });
            t.PreferTargets.Add(t.In(t.Alice, ZoneType.Battlefield, animatesArtifact ? "Mind Stone" : "Grizzly Bears").InstanceId);
        }
        // The host's static bonus leaves with the Aura. Compare the separate target of its entry trigger.
        var auraHost = targetsOutsideHost || suspectsHost
            ? (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears") : null;
        if (suspectEntry.Success && !suspectsHost)
        {
            var bear = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
            if (clearSuspect)
            {
                // CR 701.60a. Start both games with a designation the entry can remove.
                using var scope = t.Facade.Game.EnterScope();
                Majik.Core.Keywords.SuspectAction.Apply(bear, bear.Ref);
            }
            else if (suspectEntry.Value.Contains("target creature you control", StringComparison.Ordinal))
                t.PreferTargets.Add(bear.InstanceId);
        }
        if (gainControl)
            t.PreferTargets.Add(t.In(t.Bob, ZoneType.Battlefield, controlTargetName).InstanceId);
        if (goadEntry.Success)
            t.PreferTargets.Add(t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        if (auraHost is not null) t.TargetOrder.Enqueue(auraHost.InstanceId);
        var colorTarget = entryEffects.Any(effect => effect is EffectDef.ChangeColors { Who: Affected.Target })
            ? (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears") : null;
        if (colorTarget is not null)
        {
            t.PreferTargets.Add(colorTarget.InstanceId);
            t.PreferNames.Add("Blue");
        }
        var bounce = t.In(t.Alice, ZoneType.Hand, Bounce);
        trackCreatureState |= pumpsSubtypeGroup;
        if (simpleDiscard)
            t.PreferTargets.Add(t.In(t.Alice, ZoneType.Hand, "Lightning Bolt").InstanceId);
        if (returnsColoredCreature)
            t.PreferTargets.Add(t.In(t.Alice, ZoneType.Battlefield, "Stinkweed Imp").InstanceId);
        if (needsLifeGain && oracle.Contains("return up to one target creature card from your graveyard", StringComparison.Ordinal))
            t.PreferTargets.Add(t.In(t.Alice, ZoneType.Graveyard, "Grizzly Bears").InstanceId);
        if (needsAnotherCreature)
            t.PreferTargets.Add(t.In(t.Alice, ZoneType.Battlefield, "Universal Automaton").InstanceId);
        if (castWay is not null || tapsHost)
            t.PreferTargets.Add(t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        if (needsFlier)
            t.PreferTargets.Add(t.In(t.Bob, ZoneType.Battlefield, "Wind Drake").InstanceId);
        if (bonusByPower)
            t.PreferTargets.Add(t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        if (trackGroupTap || needsBlackPermanent) t.PreferTargets.Add(t.Bob.Id);
        string? before = null, after = null;
        var newlyExiled = false;
        var attached = false;
        var exileBefore = new HashSet<Guid>();
        var privateLooks = 0;
        var searches = 0;
        if (triggers.Any(frame => frame is { When: TriggerDef.EntersSelf, Effect: EffectDef.SearchForLands }))
            t.Facade.EventBus.Subscribe<ZonesSearchedEvent>(search =>
            {
                if (search.Player == t.Alice && t.Facade.LiveStack.CurrentlyResolving is TriggeredAbility { Source: var source }
                    && ReferenceEquals(source, card))
                    searches++;
            });
        if (triggers.Any(frame => frame is { When: TriggerDef.EntersSelf, Effect: EffectDef.ReorderLibraryTop }))
            t.Facade.EventBus.Subscribe<CardRevealedEvent>(look =>
            {
                if (look.From == ZoneType.Library && look.Viewers?.Contains(t.Alice) == true
                    && t.Facade.LiveStack.CurrentlyResolving is TriggeredAbility { Source: var source }
                    && ReferenceEquals(source, card))
                    privateLooks++;
            });
        IEnumerable<Guid> Exiled() => t.Facade.Seats.SelectMany(seat => seat.Zones.Exile.GetCards())
            .Where(exiled => !ReferenceEquals(exiled, card)).Select(exiled => exiled.InstanceId);
        string Observe() => Snapshot(t, card, trackCreatureState, trackGoad, trackGroupTap || tapsHost, tapsOwnLands,
            trackHexproof, trackDetain, suspectEntry.Success, auraHost, privateLooks, searches, colorTarget, mustBeBlocked);
        if (bargainEntry)
            t.Facade.EventBus.Subscribe<SpellCastEvent>(e =>
            {
                // CR 601.2h, 601.2i: measure the trigger against the board after the sacrifice.
                if (ReferenceEquals(e.Spell.Card, card)) before = Observe();
            });
        void TakeAfter()
        {
            after = Observe();
            newlyExiled = Exiled().Any(id => !exileBefore.Contains(id));
            attached = attachesOnEntry && card is Permanent { AttachedTo: not null };
        }
        if (hasSeparateTrigger)
            t.Facade.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
            {
                if (e.StackObject is TriggeredAbility { Source: var source, Definition.When: TriggerDef.EntersSelf }
                    && ReferenceEquals(source, card))
                    TakeAfter();
            });
        var moved = false;
        var movedWithoutTargeting = false;
        // CR 603.3d, 601.2c: the bounce can itself trigger an ability with optional targets.
        // Decline those targets while the bounce is still on the stack to measure the entry alone.
        t.TargetAnswer = prompt => moved && bounce.Zone == ZoneType.Stack
            && prompt.TargetsView is { MinTargets: 0 } ? new ChooseTargetsCommand([]) : null;

        var affectsTapped = row.OracleText is { } rules && (rules.Contains(", destroy all tapped creatures.", StringComparison.Ordinal)
            || rules.Contains("exile target tapped creature ", StringComparison.Ordinal)
            || rules.Contains("return target tapped creature ", StringComparison.Ordinal));
        var returnsRecentCards = row.OracleText?.Contains(
            "in your graveyard that were put there from the battlefield this turn", StringComparison.Ordinal) == true;
        var steps = t.InMain(
            () =>
            {
                // CR 603.4. Establish the same turn history before the permanent enters in both games.
                using (t.Facade.Game.EnterScope())
                {
                    if (needsOpponentLifeLoss) t.Bob.LoseLife(1);
                    if (needsLifeGain) t.Alice.GainLife(1);
                }
                // CR 400.7. A card the return can find must move from the battlefield during this turn.
                if (oracle.Contains("if you control no tapped lands, draw a card.", StringComparison.Ordinal))
                    using (t.Facade.Game.EnterScope())
                    {
                        // CR 603.4: keep both casts from tapping a land, so leaving is the only change.
                        var floating = KeywordLines.Mana(row.ManaCost) + (leaveAtOnce ? "UU" : "");
                        Majik.Core.Primitives.Fx.AddMana(t.Alice, floating, ((Card)card).Ref);
                    }
                if (returnsRecentCards)
                    using (t.Facade.Game.EnterScope())
                        t.Facade.Game.Services.Zones.MoveCard(
                            t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears"), ZoneType.Battlefield, ZoneType.Graveyard);
                // Tap after the turn's untap step so both games stock the printed tapped-creature filter.
                if (affectsTapped)
                    foreach (var seat in t.Facade.Seats)
                        ((Permanent)t.In(seat, ZoneType.Battlefield, "Grizzly Bears")).Tap();
                before = Observe();
                exileBefore.UnionWith(Exiled());
                return LiveTable.Cast(card) with { CastOptionId = castWay };
            },
            () =>
            {
                if (!hasSeparateTrigger) TakeAfter();
                return null;
            });
        GameCommand? Alice(PromptDto p)
        {
            if (leaveAtOnce && !moved && t.StackCount > 0
                && t.Facade.LiveStack.Top is ITriggeredAbility { Source: var source } && ReferenceEquals(source, card)
                && card.Zone == ZoneType.Battlefield)
            {
                // A source with shroud can still leave before its trigger resolves (CR 113.7a, 702.18a).
                // Exile the source of a random discard so both games have the same eligible hand (CR 701.9a).
                if (randomDiscard || card is Permanent permanent && CombatAbilities.HasKeyword(permanent, "Shroud"))
                {
                    using (t.Facade.Game.EnterScope())
                        t.Facade.Game.Services.Zones.MoveCard(card, ZoneType.Battlefield,
                            randomDiscard ? ZoneType.Exile : ZoneType.Hand);
                    moved = movedWithoutTargeting = true;
                    return steps(p);
                }

                // The permanent leaves while its enters ability waits on the
                // stack: Alice returns it to her hand with Boomerang. Only Boomerang aims at it: a trigger on
                // that cast (Oji, the Exquisite Blade) must not blink it out of the way.
                t.TargetOrder.Enqueue(card.InstanceId);
                moved = true;
                return LiveTable.Cast(bounce);
            }
            // Back in hand, it is what her enters ability discards, if it discards.
            if (!simpleDiscard && moved && card.Zone == ZoneType.Hand && !t.PreferTargets.Contains(card.InstanceId))
                t.PreferTargets.Insert(0, card.InstanceId);
            return steps(p);
        }

        await t.RunAsync(Alice);
        var left = !leaveAtOnce || (moved && card.Zone != ZoneType.Battlefield
            && (movedWithoutTargeting || bounce.Zone is not (ZoneType.Hand or ZoneType.Stack)));
        var cast = (leaveAtOnce || card.Zone != ZoneType.Hand) && after != null && left;
        return (cast, before ?? "", after ?? "", string.Join(" / ", t.Problems).Replace('\t', ' ').Replace('\n', ' '), newlyExiled, attached);
    }

    private static string? LookWitness(string name, string line)
    {
        if (!EntersSelf.IsMatch(SelfAsTilde(name, line))) return null;
        var look = line.IndexOf(", look at the top ", StringComparison.Ordinal);
        if (look < 0) look = line.IndexOf(", reveal the top ", StringComparison.Ordinal);
        if (look < 0) return null;
        var words = line[(look + 2)..];
        var instruction = TopTakeObserver.Match(words);
        return (instruction.Success ? TopTakeObserver.Witnesses(instruction.Value).FirstOrDefault() : null)
            ?? LookAssignmentsObserver.LibraryWitness(words);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheInventorySeesASubtypeBonusOnBothSidesAfterItsSourceLeaves(bool missing)
    {
        const string name = "Goblin Pyromancer";
        var original = NamedCardFactory.DeclaredDefinitionOf(name)!;
        var face = original.Faces.Single();
        var entry = face.Abilities.OfType<TriggeredAbilityDef>().Single(frame => frame.When is TriggerDef.EntersSelf);
        var effect = missing ? (EffectDef)new EffectDef.Draw(new QuantityDef.Fixed(0))
            : EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn(3, 0);
        var changed = new FaceDef(face.Printed,
            new Seq<Majik.Core.Layers.AbilityDef>(face.Abilities.Select(ability => ability == entry ? entry with { Effect = effect } : ability)));
        var altered = new CardDefinition(name, original.Layout, Seq.Of(changed), original.DefinitionKey);

        var stays = await Play(name, leaveAtOnce: false);
        var leaves = await Play(name, leaveAtOnce: true);
        var mutant = await Play(name, leaveAtOnce: true, altered);

        Assert.True(stays.Cast && leaves.Cast && mutant.Cast);
        Assert.NotEqual(stays.Before, stays.After);
        Assert.Equal(stays.After, leaves.After);
        Assert.NotEqual(leaves.After, mutant.After);
    }

    [Fact]
    [Trait("ReleaseCohortFiltered", "MAJIK_UPDATE_ENTERS_INVENTORY")]
    public async Task EveryEntersAbility_ResolvesTheSame_WhenItsPermanentHasLeft()
    {
        var filter = CardFilter.ForReleaseInventory();
        var rows = new List<string>();
        var lost = new List<string>();
        var exiledForGood = new List<string>();
        var played = await GuardSweep.SelectAsync(filter.Of(Candidates(), name => name), async name =>
            (name, stays: await Play(name, leaveAtOnce: false), leaves: await Play(name, leaveAtOnce: true)));
        foreach (var (name, stays, leaves) in played)
        {
            var duration = IsDuration(name);
            var needsSource = HasOnlySourcePresenceEntryConditions(name);
            if (needsSource && stays.Cast && leaves.Cast)
                leaves.After.Should().Be(leaves.Before, $"{name} checks that its source is still on the battlefield (CR 603.4)");
            var verdict =
                !stays.Cast || !leaves.Cast ? "unmeasured"
                : stays.Attached && !leaves.Attached && leaves.After == stays.After ? "source-attachment"
                : duration && leaves.NewlyExiled ? "duration-exiled"
                : stays.After == stays.Before ? "no-effect"
                : leaves.After == stays.After ? "kept"
                : needsSource ? "source-condition"
                // CR 610.3b, 608.2c: an expired exile leaves no card in exile. Other instructions still resolve.
                : duration ? (stays.NewlyExiled || leaves.After == leaves.Before ? "duration" : "duration-exiled")
                : leaves.After == leaves.Before ? "lost"
                : "differs";
            rows.Add($"{name}\t{verdict}");
            if (verdict == "lost") lost.Add(name);
            if (verdict == "duration-exiled") exiledForGood.Add(name);
            if (verdict is "lost" or "differs" or "duration-exiled")
                _out.WriteLine($"{name}: {verdict}\n  stays:  {stays.After}\n  leaves: {leaves.After}\n  before: {stays.Before}{(leaves.Problems.Length > 0 ? "\n  problems: " + leaves.Problems : "")}");
        }

        var path = Path.Combine(TestsRoot(), "DeckCardBehaviour", "enters-trigger-inventory.tsv");
        _out.WriteLine(string.Join("\n", rows.GroupBy(r => r.Split('\t')[1]).Select(g => $"{g.Key}: {g.Count()}")));
        lost.Except(LostAllowed.Keys).Should().BeEmpty(
            "an enters ability resolves even if its source has left the battlefield (CR 603.6a, 603.10)");
        LostAllowed.Keys.Where(filter.Lists).Except(lost).Should().BeEmpty("a listed card is fixed: remove its entry");
        exiledForGood.Should().BeEmpty(
            "an \"until this leaves the battlefield\" exile whose source has left exiles nothing (CR 610.3b, #4120)");
        ExceptionInventory.ShouldList(path, "# card\tverdict, only where it is not kept (#3998; MAJIK_UPDATE_ENTERS_INVENTORY=1)", "kept", rows, 560,
            update: Environment.GetEnvironmentVariable("MAJIK_UPDATE_ENTERS_INVENTORY") == "1",
            $"the checked-in inventory lists every card whose verdict is not \"kept\"; {GeneratedTables.HowToRegenerate("enters")}", filter, preserveOtherCards: true);
    }

    private static string TestsRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.Core.Api.Tests.csproj"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Majik.Core.Api.Tests project root not found");
    }
}
