using Majik.Core.Effects;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="TriggeredLineFamily"/> (#6296): for every distinct reading, a source with that one ability has its
/// event and every permanent of a mixed board is afterwards as the printed words say (CR 603.2, 603.3d, 608.2b).
/// </summary>
public sealed class TriggeredLineProof : WholeLineProof<TriggeredLineFamily>
{
    private const string Expected = "expected";
    private const string DiscoveredReading = "discovered-reading";
    private const string LandAndTurnFacts = "land-and-turn-facts";
    private const string DepartureCondition = "departure-condition";
    private const string KickedEntryReward = "kicked-entry-reward";
    private const string BoundTokenCount = "bound-token-count";
    private const string KickedSweep = "kicked-sweep";
    private const string KickedCastReward = "kicked-cast-reward";
    private const string TeamworkWatcher = "teamwork-watcher";
    private const string Incubator = "incubator";

    /// <summary>The line of a reading with the source as "~", which is how the games read it.</summary>
    internal static string Line(LineReading node) =>
        node.Parameters[(node.Parameters.IndexOf(';') + 1)..].Replace('^', ',');

    public override string PartitionOf(LineReading node) => node.Parameters[..node.Parameters.IndexOf(';')];

    internal static bool IsUpkeepExilePlay(LineReading node) =>
        node.Parameters.StartsWith(TriggeredLineFamily.UpkeepExilePlay + ";", StringComparison.Ordinal);

    internal static bool IsQualifiedAttackStun(LineReading node) =>
        node.Parameters.StartsWith(TriggeredLineFamily.QualifiedAttackStun + ";", StringComparison.Ordinal);

    internal static bool IsEachCombatDouble(LineReading node) =>
        node.Parameters.StartsWith(TriggeredLineFamily.EachCombatDouble + ";", StringComparison.Ordinal);

    private static bool IsExpendOpponentDamage(LineReading node) =>
        node.Parameters.StartsWith(TriggeredLineFamily.ExpendOpponentDamage + ";", StringComparison.Ordinal);

    private static bool IsCreatureCastPump(LineReading node) =>
        node.Parameters.StartsWith(TriggeredLineFamily.CreatureCastPump + ";", StringComparison.Ordinal);

    protected override CardEntity Host(LineReading node)
    {
        if (IsUpkeepExilePlay(node))
            return new CardEntity { Name = "Source", TypeLine = "Enchantment", OracleText = Family.TryRender(node) };
        if (node.Rest is { } linked && EmbeddedCardRepository.Shared.GetByName(linked) is { } source)
        {
            var bargain = LinkedCastInAGameTests.ReadsBargainEntry(TriggeredLineFamily.Frame(node));
            var price = PrintedLines.Of(source).Single(line => bargain ? LineText.Bare(line.RecordText) == "Bargain"
                : line.RecordText.StartsWith("Kicker ", StringComparison.Ordinal));
            return new CardEntity
            {
                Name = source.Name, TypeLine = source.TypeLine,
                OracleText = price.RecordText + "\n" + Family.TryRender(node),
            };
        }
        var frame = TriggeredLineFamily.Frame(node);
        var host = frame?.When is TriggerDef.PlayerAttacks { AgainstEnchantedPlayer: true }
            ? new CardEntity { Name = "Source", TypeLine = "Enchantment — Aura" }
            : TriggeredLineFamily.HostFor(Line(node), node.Self, linked: null,
                readsCastX: frame is not null && ReturnFromGraveyardRow.ReadsCastX(frame));
        return new CardEntity
        {
            Name = host.Name, TypeLine = host.TypeLine, ManaCost = host.ManaCost,
            OracleText = Family.TryRender(node)?.Replace(" • ", "\n• ", StringComparison.Ordinal),
        };
    }

    public override void Arrange(LineReading node, Scene scene)
    {
        if (RoleAndIncubateInstructionInAGameTests.IsIncubationFixture(Line(node)))
        {
            scene.Facts[Incubator] = Line(node);
            return;
        }
        var frame = TriggeredLineFamily.Frame(node);
        // Exercise the optional branch and its exact payoff on their own witnesses.
        if (frame?.Effect is EffectDef.RevealTopIf { SharesCreatureType: true }
            or EffectDef.LookAndTakeToHand { OnMiss: not null })
        {
            scene.Facts[Expected] = TriggeredWords.Of(Line(node));
            return;
        }
        if (TeamworkInAGameTests.RecognizesWatcher(frame))
        {
            scene.Facts[TeamworkWatcher] = frame!.When is TriggerDef.BecomesTapped;
            return;
        }
        if (KickedCastRewardInAGameTests.Witness(frame) is { } watcher)
        {
            scene.Facts[KickedCastReward] = watcher;
            return;
        }
        if (LinkedCastInAGameTests.ReadsBargainEntry(frame))
        {
            scene.Facts["bargain entry"] = node.Rest;
            return;
        }
        if (KickedEntryRewardInAGameTests.Reads(frame))
        {
            scene.Facts[KickedEntryReward] = node.Rest;
            return;
        }
        if (KickedEntryReplacementInAGameTests.IsSweep(frame))
        {
            scene.Facts[KickedSweep] = Line(node).Contains("destroy all lands", StringComparison.Ordinal);
            return;
        }
        if (frame is not null && DepartureConditionCardGame.Plays(frame))
        {
            scene.Facts[DepartureCondition] = frame;
            return;
        }
        if (frame is not null && LandAndTurnFactTriggerCardGame.PlanFixture(scene.Game, frame, frame) is not null)
        {
            scene.Facts[LandAndTurnFacts] = frame;
            return;
        }
        if (frame is not null && BoundTokenTriggerCardGame.PlanFixture(scene.Game, frame, frame) is not null)
        {
            scene.Facts[BoundTokenCount] = frame;
            return;
        }
        if (PermanentBanGame.IsDetain(Line(node)))
            return;
        if (WatchedDeathInAGameTests.IsCountedSelfDeath(node) || TriggeredPartitionGame.For(PartitionOf(node)) is not null)
        {
            scene.Facts[DiscoveredReading] = node;
            return;
        }
        if (IsQualifiedAttackStun(node)
            || PartitionOf(node) == TriggeredLineFamily.SubtypeCombatHitDraw)
            scene.Facts[Expected] = Line(node);
        else if (IsExpendOpponentDamage(node)) scene.Facts[Expected] = ExpendOpponentDamageInAGameTests.Expected(node);
        else if (IsCreatureCastPump(node)) scene.Facts[Expected] = CreatureCastPumpInAGameTests.Expected(node);
        else if (!IsUpkeepExilePlay(node) && PartitionOf(node) is not (TriggeredLineFamily.EntryToughnessLife or TriggeredLineFamily.EntryGoldCounter
            or TriggeredLineFamily.EachCombatDouble or TriggeredLineFamily.DamageReceivedDraw
            or TriggeredLineFamily.FilteredCastOpponentDamage))
            scene.Facts[Expected] = TriggeredWords.Of(Line(node));
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        if (IsUpkeepExilePlay(node))
        {
            after[0].Library.Should().Be(before[0].Library - 1);
            after[0].Exile.Should().Be(before[0].Exile + 1);
            return;
        }
        if (PartitionOf(node) == TriggeredLineFamily.EntryToughnessLife)
        {
            after[0].Life.Should().Be(before[0].Life + 11);
            after[1].Life.Should().Be(before[1].Life);
            return;
        }
        if (!IsQualifiedAttackStun(node) && !IsExpendOpponentDamage(node)
            && !IsCreatureCastPump(node)
            && PartitionOf(node) != TriggeredLineFamily.SubtypeCombatHitDraw
            && scene.Facts.TryGetValue(Expected, out var words))
            ((TriggeredWords)words!).Trigger.Should().Be(TriggeredWords.Of(Line(node)).Trigger);
    }

    // What happens is what the words of the arranged reading say; only the ability is the played one's.
    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var frame = TriggeredLineFamily.Frame(node)
            ?? throw new NotSupportedException($"{FamilyId} does not read {node.Parameters}.");
        if (scene.Facts.GetValueOrDefault(Incubator) is string incubation)
            return RoleAndIncubateInstructionInAGameTests.IncubationFixture(scene.Game, incubation, omitLine ? null : frame);
        if (PermanentBanGame.IsDetain(Line(node)))
            return PermanentBanGame.PlayTriggerFixture(scene.Game, Line(node), omitLine ? null : frame);
        // What the generator writes for the line is that ability and nothing beside it.
        if (Family.Define(node) is { } defined) defined.Should().Equal([frame], $"{node.Parameters} is one ability");
        if (scene.Facts.GetValueOrDefault(TeamworkWatcher) is bool watchesTap)
            return TeamworkInAGameTests.PlayWatcherReading(scene.Game, watchesTap, omitLine ? null : frame);
        if (scene.Facts.GetValueOrDefault(KickedCastReward) is string watcher)
            return KickedCastRewardInAGameTests.PlayReading(scene.Game, watcher, omitLine ? null : frame);
        if (scene.Facts.GetValueOrDefault("bargain entry") is string bargainer)
            return LinkedCastInAGameTests.PlayEntryReading(scene.Game, bargainer, omitLine ? null : frame);
        if (scene.Facts.GetValueOrDefault(KickedEntryReward) is string entrant)
            return KickedEntryRewardInAGameTests.PlayReading(scene.Game, entrant, omitLine ? null : frame);
        if (scene.Facts.TryGetValue(KickedSweep, out var sweep) && sweep is bool sweepsLand)
            return KickedEntryReplacementInAGameTests.PlayReading(scene.Game, node.Rest!, sweepsLand, omitLine ? null : frame);
        if (scene.Facts.TryGetValue(DepartureCondition, out var condition) && condition is TriggeredAbilityDef departure)
            return DepartureConditionCardGame.PlayFixture(scene.Game, departure, omitLine ? null : frame);
        if (scene.Facts.TryGetValue(LandAndTurnFacts, out var wording) && wording is TriggeredAbilityDef expected)
            return LandAndTurnFactTriggerCardGame.PlanFixture(scene.Game, expected, omitLine ? null : frame)!();
        if (scene.Facts.GetValueOrDefault(BoundTokenCount) is TriggeredAbilityDef bound)
            return BoundTokenTriggerCardGame.PlanFixture(scene.Game, bound, omitLine ? null : frame)!();
        if (scene.Facts.TryGetValue(DiscoveredReading, out var original) && original is LineReading printed)
        {
            if (WatchedDeathInAGameTests.IsCountedSelfDeath(printed))
                return WatchedDeathInAGameTests.PlayCountedSelfDeath(scene.Game, printed, omitLine ? null : frame);
            if (TriggeredPartitionGame.For(PartitionOf(printed)) is { } partition)
                return partition.Play(scene.Game, printed, omitLine ? null : frame);
        }
        if (PartitionOf(node) == TriggeredLineFamily.DamageReceivedDraw)
            return RipjawRaptorInAGameTests.Baseline(scene.Game, omitLine ? null : frame);
        if (PartitionOf(node) == TriggeredLineFamily.EntryToughnessLife)
            return VerdantSunsAvatarInAGameTests.Baseline(scene.Game, omitLine ? null : frame);
        if (PartitionOf(node) == TriggeredLineFamily.SubtypeCombatHitDraw)
            return CuriousAltisaurInAGameTests.Baseline(scene.Game,
                CuriousAltisaurInAGameTests.SubtypeOf((string)scene.Facts[Expected]!), omitLine ? null : frame);
        if (PartitionOf(node) == TriggeredLineFamily.EntryGoldCounter)
        {
            var definition = CardDefinition.Artifact("Fixture Source", "");
            if (!omitLine) definition.WithAbility(frame);
            var source = (Permanent)scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
            return DragonsHoardInAGameTests.PlayEntries(scene.Game, scene.You, scene.Game.Bob, source);
        }
        if (IsUpkeepExilePlay(node))
            return CountOnLuckInAGameTests.PlayReading(scene.Game, omitLine ? null : frame);
        if (IsEachCombatDouble(node))
            return EachCombatDoubleInAGameTests.Baseline(scene.Game, omitLine ? null : frame);
        if (IsExpendOpponentDamage(node))
            return ExpendOpponentDamageInAGameTests.Baseline(scene.Game, ((int, int))scene.Facts[Expected]!, omitLine ? null : frame);
        if (PartitionOf(node) == TriggeredLineFamily.FilteredCastOpponentDamage)
            return FirespitterWhelpInAGameTests.Baseline(scene.Game, omitLine ? null : frame);
        if (IsCreatureCastPump(node))
            return CreatureCastPumpInAGameTests.Baseline(scene.Game, ((int, int))scene.Facts[Expected]!, omitLine ? null : frame);
        if (IsQualifiedAttackStun(node))
            return QualifiedAttackStunGame.PlayReading(scene.Game, (string)scene.Facts[Expected]!, omitLine ? null : frame);
        var words = (TriggeredWords)scene.Facts[Expected]!;
        var ability = omitLine ? null : frame;
        return words.Own is LookAndTakeEffectGame && LookAndTakePhrase.HasFallback(words.OwnWords!)
            ? PlayBothLookChoices(scene.Game, words, ability)
            : Play(scene.Game, words, ability);
    }

    private static async Task PlayBothLookChoices(TestGame game, TriggeredWords words, TriggeredAbilityDef? ability)
    {
        await Play(game, words, ability);
        using var decline = new TestGame();
        await Play(decline, words with { DeclinesTopTake = true }, ability);
    }

    /// <summary>A source of the kind the words speak of, with the one ability.</summary>
    internal static async Task Play(TestGame game, TriggeredWords words, TriggeredAbilityDef? ability,
        bool sourceLeaves = false, int seats = 2, bool entryReplacedWithTapped = false)
    {
        var you = game.Alice;
        var excludedSelf = words.Optional && TriggeredLineGames.EntryOf(words.Trigger) is
            { Another: true, Controller: "you" } entry ? entry : null;
        var power = excludedSelf is null ? 3 : TriggeredLineGames.EntryPower(excludedSelf);
        // The bounded sweep witness needs a source outside its group. Self-exile has a separate duration game.
        var mana = words is { WhileSource: true, Own: GroupRemovalEffectGame } ? "{6}" : "";
        // CR 303.4m, 301.5f: "enchanted" and "equipped creature" are what the source is attached to, whatever its subtype.
        var definition = words.EntersUntapped ? CardDefinition.Land("Fixture Source")
            : words.UpkeepIf is not null || words.SelfEntryMinimumPower is not null
            ? CardDefinition.Enchantment("Fixture Source", "")
            : words.Subject is "equipped creature" or "enchanted creature" || TriggeredWords.ExcludesEnchantedCreature(words.Subject)
            ? CardDefinition.Artifact("Fixture Source", "").WithSubtypes(CardSubtype.Equipment)
            : CardDefinition.Creature("Fixture Source", mana, power, 8);
        if (words.Own is KinshipEffectGame) definition.WithSubtypes(CardSubtype.Elf);
        if (ability is not null) definition.WithAbility(ability);
        var card = (Card)DefinitionBuild.Build(definition.Build(), you);
        if (words.EntersItself || excludedSelf is not null)
        {
            await TriggeredLineGames.Play(game, you, game.Bob, words, () => (Permanent)game.Enter(you, card), null,
                sourceLeaves, entryReplacedWithTapped: entryReplacedWithTapped);
            return;
        }
        var source = (Permanent)game.Place(you, card);
        source.ClearSummoningSickness();
        await TriggeredLineGames.Play(game, you, game.Bob, words, null, source, sourceLeaves);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var at = node.Parameters.IndexOf(';') + 1;
        var partition = node.Parameters[..at];
        var line = node.Parameters[at..];
        LineReading With(string changed) => node with { Parameters = partition + changed };
        if (Regex.IsMatch(line, @"\bcreatures? you control with base power and toughness ")
            && PrintedBaseSize.Of(line) is { } baseSize)
        {
            yield return With(PrintedBaseSize.Phrase().Replace(line, $"with base power and toughness {baseSize.Power + 1}/{baseSize.Toughness}"));
            yield return With(PrintedBaseSize.Phrase().Replace(line, $"with base power and toughness {baseSize.Power}/{baseSize.Toughness + 1}"));
            if (line.StartsWith("Whenever one or more other creatures ", StringComparison.Ordinal))
            {
                yield return With(line.Replace("one or more other creatures", "one or more creatures", StringComparison.Ordinal));
                yield return With(line.Replace("one or more other creatures", "another creature", StringComparison.Ordinal)
                    .Replace(" enter^", " enters^", StringComparison.Ordinal));
            }
        }
        if (line.Contains("you skip your next two turns", StringComparison.Ordinal))
            yield return With(line.Replace("you skip your next two turns", "you skip your next turn", StringComparison.Ordinal));
        else if (line.Contains("you skip your next turn", StringComparison.Ordinal))
            yield return With(line.Replace("you skip your next turn", "you skip your next two turns", StringComparison.Ordinal));
        if (line.StartsWith(KickedCastRewardInAGameTests.Head, StringComparison.Ordinal))
        {
            yield return With(line.Replace("cast a kicked spell", "cast a spell", StringComparison.Ordinal));
            yield return With(line.Replace("you cast a kicked spell", "an opponent casts a kicked spell", StringComparison.Ordinal));
            if (InstructionGame.ReadBaseSize(line) is { } size)
                yield return With(line.Replace($"{size.Power}/{size.Toughness}", $"{size.Power + 1}/{size.Toughness}", StringComparison.Ordinal));
            if (line.Contains("the number of times that spell was kicked", StringComparison.Ordinal))
                yield return With(line.Replace("the number of times that spell was kicked", "1", StringComparison.Ordinal));
        }
        if (line.Contains("if that spell was kicked", StringComparison.Ordinal))
            yield return With(line.Replace(" if that spell was kicked^", "", StringComparison.Ordinal));
        foreach (var changed in TopTakeObserver.Mutations(line.Replace('^', ',')))
            yield return With(changed.Replace(',', '^'));
        if (LookAssignmentsObserver.Reads(line))
            foreach (var changed in LookAssignmentsObserver.Mutations(line))
                yield return With(changed.Replace(',', '^'));
        if (IsCreatureCastPump(node))
        {
            yield return With(Regex.Replace(line, @"/\+(\d+)", m => $"/+{int.Parse(m.Groups[1].Value) + 1}"));
            yield return With(line.Replace("you cast", "an opponent casts", StringComparison.Ordinal));
            yield return With(line.Replace("a creature spell", "a green creature spell", StringComparison.Ordinal));
            yield return With(line.Replace("creature you control", "creature", StringComparison.Ordinal));
        }
        if (TriggeredPartitionGame.For(PartitionOf(node)) is { } proof)
            foreach (var changed in proof.MutateReadings(node)) yield return changed;
        if (line.Contains("deals that much damage to each ", StringComparison.Ordinal))
        {
            yield return With(line.Replace("that much damage", "that many damage", StringComparison.Ordinal));
            if (line.Contains("each other opponent", StringComparison.Ordinal))
                yield return With(line.Replace("each other opponent", "each opponent", StringComparison.Ordinal));
            else if (line.Contains("each opponent", StringComparison.Ordinal))
                yield return With(line.Replace("each opponent", "each other opponent", StringComparison.Ordinal));
            else if (line.Contains("damage to each player", StringComparison.Ordinal))
                yield return With(line.Replace("damage to each player", "damage to you", StringComparison.Ordinal));
            else if (line.Contains("damage to each creature that player controls", StringComparison.Ordinal))
                yield return With(line.Replace("damage to each creature that player controls", "damage to that player", StringComparison.Ordinal));
        }
        if (IsExpendOpponentDamage(node))
        {
            var (_, damage) = ExpendOpponentDamageInAGameTests.Expected(node);
            yield return With(line.Replace($"deals {damage} damage", $"deals {damage + 1} damage", StringComparison.Ordinal));
            yield return With(line.Replace("each opponent", "each player", StringComparison.Ordinal));
        }
        if (PartitionOf(node) == TriggeredLineFamily.FilteredCastOpponentDamage)
        {
            yield return With(line.Replace("noncreature", "creature", StringComparison.Ordinal));
            yield return With(line.Replace("or Dragon", "or Goblin", StringComparison.Ordinal));
            yield return With(line.Replace("or Dragon", "and Dragon", StringComparison.Ordinal));
            yield return With(line.Replace("deals 1 damage", "deals 2 damage", StringComparison.Ordinal));
            yield return With(line.Replace("each opponent", "each player", StringComparison.Ordinal));
        }
        if (IsQualifiedAttackStun(node))
        {
            yield return With(line.Replace("another Dinosaur", "another Bird"));
            yield return With(line.Replace("another Dinosaur", "a Dinosaur"));
            yield return With(line.Replace("a stun counter", "two stun counters"));
            yield return With(line.Replace("attacks while you don't control", "attacks^ if you don't control"));
        }
        if (partition == TriggeredLineFamily.DamageReceivedDraw + ";")
        {
            yield return With(line.Replace("is dealt damage", "is dealt combat damage", StringComparison.Ordinal));
            yield return With(line.Replace("is dealt damage", "deals damage", StringComparison.Ordinal));
            yield return With(line.Replace("~ is dealt damage", "another creature is dealt damage", StringComparison.Ordinal));
            yield return With(line.Replace("draw a card", "you may draw a card", StringComparison.Ordinal));
        }
        if (IsEachCombatDouble(node))
        {
            yield return With(line.Replace("each combat", "combat on your turn", StringComparison.Ordinal));
            yield return With(line.Replace("each creature", "each other creature", StringComparison.Ordinal));
            yield return With(line.Replace("double", "triple", StringComparison.Ordinal));
            yield return With(line.Replace("power and toughness", "power", StringComparison.Ordinal));
            yield return With(line.Replace("end of turn", "end of combat", StringComparison.Ordinal));
        }
        if (partition == TriggeredLineFamily.UpkeepExilePlay + ";")
        {
            yield return With(line.Replace("top card", "top two cards").Replace("that card", "those cards"));
            yield return With(line.Replace("You may play that card this turn", "Until the end of your next turn^ you may play that card"));
            yield return With(line.Replace("your upkeep", "your end step"));
            yield return With(line.Replace("play that card", "cast that card"));
            yield return With(line.Replace("exile the top", "you may exile the top"));
            yield return With(line.Replace("your library", "an opponent's library"));
            yield return With("Landfall — " + line);
            yield return With(line.Replace("^ exile", "^ if you control a creature with power 4 or greater^ exile"));
        }
        if (line.Contains("create that many ", StringComparison.Ordinal))
        {
            var combat = line.Contains("combat damage", StringComparison.Ordinal);
            yield return With(line.Replace("create that many ", combat ? "create two " : "create three ", StringComparison.Ordinal));
            if (combat) yield return With(line.Replace("combat damage", "damage", StringComparison.Ordinal));
            if (line.Contains("create that many tapped ", StringComparison.Ordinal))
                yield return With(line.Replace("create that many tapped ", "create that many ", StringComparison.Ordinal));
            if (line.Contains("Blood tokens", StringComparison.Ordinal))
                yield return With(line.Replace("Blood tokens", "Treasure tokens", StringComparison.Ordinal));
            if (line.Contains("Treasure tokens", StringComparison.Ordinal))
                yield return With(line.Replace("Treasure tokens", "Blood tokens", StringComparison.Ordinal));
            if (line.Contains("with prowess", StringComparison.Ordinal))
                yield return With(line.Replace("with prowess", "with flying", StringComparison.Ordinal));
        }
        if (line.Contains("put that many +1/+1 counters", StringComparison.Ordinal))
            yield return With(line.Replace("put that many ", "put three ", StringComparison.Ordinal));
        foreach (var price in SacrificePriceFixture.Mutations(line)) yield return With(price);
        foreach (var mill in MillInstructionGame.Mutations(line)) yield return With(mill);
        var mutated = OrdinalCastGame.ChangeOrdinal(line);
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"\+(\d)/", m => $"+{int.Parse(m.Groups[1].Value) + 1}/");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @" -(\d)/-(\d)", m => $" -{int.Parse(m.Groups[1].Value) + 1}/-{m.Groups[2].Value}");
        if (mutated != line) yield return With(mutated);
        mutated = line.Replace("put a +1/+1 counter", "put two +1/+1 counters", StringComparison.Ordinal);
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"\b(gains?) (?!flying)[a-z ]+?(?= until| and |\^)", "$1 flying");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"\b(gains?) flying\b", "$1 trample");
        if (mutated != line) yield return With(mutated);
        const string otherThanEnchanted = " other than enchanted creature";
        if (line.Contains(otherThanEnchanted, StringComparison.Ordinal))
        {
            yield return With(line.Replace(otherThanEnchanted, "", StringComparison.Ordinal));
            if (line.Contains("until end of turn", StringComparison.Ordinal))
                yield return With(line.Replace("until end of turn", "for as long as you control this Aura", StringComparison.Ordinal));
        }
        mutated = line.Contains("can't block", StringComparison.Ordinal)
            ? line.Replace("can't block", "can't be blocked", StringComparison.Ordinal)
            : line.Replace("can't be blocked", "can't block", StringComparison.Ordinal);
        if (mutated != line) yield return With(mutated);
        // The mana to spend: one more, and one fewer where there is one fewer (CR 700.14).
        mutated = Regex.Replace(line, @"expend (\d+)", m => $"expend {int.Parse(m.Groups[1].Value) + 1}");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"expend (\d+)", m => $"expend {Math.Max(1, int.Parse(m.Groups[1].Value) - 1)}");
        if (mutated != line) yield return With(mutated);
        // What a player draws or gains is one more, one fewer, or the other of the two.
        mutated = Regex.Replace(line, @"\bdraw a card\b", "draw two cards");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"\bdraw (?:two|three|four|five) cards\b", "draw a card");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"\byou gain (\d+) life\b", m => $"you gain {int.Parse(m.Groups[1].Value) + 1} life");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"\bdraw a card\b", "you gain 1 life");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"\byou gain \d+ life\b", "draw a card");
        if (mutated != line) yield return With(mutated);
        if (partition == TriggeredLineFamily.OptionalEntersYours + ";" || partition == TriggeredLineFamily.OptionalEntersAny + ";")
        {
            yield return With(line.Replace("you may ", "", StringComparison.Ordinal));
            mutated = line.Replace("Whenever another ", "Whenever a ", StringComparison.Ordinal);
            if (mutated != line) yield return With(mutated);
            mutated = Regex.Replace(line, @"\bpower (\d+) or greater",
                m => $"power {int.Parse(m.Groups[1].Value) + 1} or greater");
            if (mutated != line) yield return With(mutated);
        }
        if (partition is TriggeredLineFamily.StepIf + ";" or TriggeredLineFamily.EntersIf + ";")
        {
            yield return With(Regex.Replace(line, @"\bpower (\d+) or greater",
                m => $"power {int.Parse(m.Groups[1].Value) + 1} or greater"));
            yield return With(Regex.Replace(line, @"\bpower (\d+) or greater",
                m => $"power {int.Parse(m.Groups[1].Value) - 1} or greater"));
        }
        if (partition == TriggeredLineFamily.EntersIf + ";")
        {
            yield return node with { Parameters = TriggeredLineFamily.Enters + ";When ~ enters^ draw a card." };
            yield return With(line.Replace("you control", "an opponent controls", StringComparison.Ordinal));
            yield return With(line.Replace("draw a card", "you may draw a card", StringComparison.Ordinal));
            yield return With(line.Replace("When ~ enters", "When ~ dies", StringComparison.Ordinal));
            yield return With("Landfall — " + line);
        }
        if (partition == TriggeredLineFamily.UpkeepLandTokens + ";")
        {
            var count = Regex.Match(line, @"\bif you control ([a-z]+) or more lands\b").Groups[1].Value;
            var number = Array.IndexOf(KeywordActionLineFamily.Words, count);
            number.Should().BeInRange(2, KeywordActionLineFamily.Words.Length - 1);
            var fewer = KeywordActionLineFamily.Words[number - 1];
            yield return With(line.Replace($"{count} or more lands", $"{fewer} or more lands", StringComparison.Ordinal));
            if (number + 1 < KeywordActionLineFamily.Words.Length)
            {
                var more = KeywordActionLineFamily.Words[number + 1];
                yield return With(line.Replace($"{count} or more lands", $"{more} or more lands", StringComparison.Ordinal));
            }
            yield return With(line.Replace("your upkeep", "your end step", StringComparison.Ordinal));
            yield return With(line.Replace($"if you control {count} or more lands^ ", "", StringComparison.Ordinal));
        }
        mutated = Regex.Replace(line, @"\bcreate (a|two|that many) (\d+)/(\d+) ", m => $"create {m.Groups[1].Value} {int.Parse(m.Groups[2].Value) + 1}/{m.Groups[3].Value} ");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"\bcreate (a|two|that many) (\d+)/(\d+) ", m => $"create {m.Groups[1].Value} {m.Groups[2].Value}/{int.Parse(m.Groups[3].Value) + 1} ");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"(\bcreate (?:a|two) \d+/\d+) (\w+) (\w+) creature token", m =>
            $"{m.Groups[1].Value} {(m.Groups[2].Value == "red" ? "blue" : "red")} {m.Groups[3].Value} creature token");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"(\bcreate (?:a|two) \d+/\d+ \w+) (\w+) creature token", m =>
            $"{m.Groups[1].Value} {(m.Groups[2].Value == "Dragon" ? "Bird" : "Dragon")} creature token");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"\b(creature tokens?)( with flying)?\.", m =>
            m.Groups[2].Success ? $"{m.Groups[1].Value}." : $"{m.Groups[1].Value} with flying.");
        if (mutated != line) yield return With(mutated);
        mutated = Regex.Replace(line, @"\bcreate (a|two)( \d+/\d+ \w+ \w+ creature token)s?",
            m => m.Groups[1].Value == "a" ? $"create two{m.Groups[2].Value}s" : $"create a{m.Groups[2].Value}");
        if (mutated != line) yield return With(mutated);
        // The partition alone, and then the event with it: neither is the line that was read.
        var other = partition == TriggeredLineFamily.Attacks + ";" ? TriggeredLineFamily.Enters : TriggeredLineFamily.Attacks;
        yield return node with { Parameters = $"{other};{line}" };
        var event_ = partition == TriggeredLineFamily.Step + ";"
            ? line.Replace("your upkeep", "your end step", StringComparison.Ordinal) : line;
        if (event_ != line) yield return With(event_);
        if (partition == TriggeredLineFamily.SpellCastPower + ";")
        {
            foreach (Match power in Regex.Matches(line, @"\bpower is (\d+) or greater"))
            {
                var number = power.Groups[1];
                var value = int.Parse(number.Value, System.Globalization.CultureInfo.InvariantCulture);
                foreach (var changed in new[] { value - 1, value + 1 }.Where(v => v >= 0))
                    yield return With(line[..number.Index] + changed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + line[(number.Index + number.Length)..]);
            }
            yield return With(line.Replace("equal to ~'s power", "equal to that spell's power", StringComparison.Ordinal));
            yield return With(line.Replace("to each opponent", "to each player", StringComparison.Ordinal));
        }
        if (partition == TriggeredLineFamily.SpellCastDraw + ";")
        {
            var kind = line.StartsWith("Whenever you cast a creature", StringComparison.Ordinal) ? "an artifact" : "a creature";
            yield return With(Regex.Replace(line, @"^Whenever you cast an? (artifact|creature|enchantment|noncreature) spell", $"Whenever you cast {kind} spell"));
        }
        if (partition is TriggeredLineFamily.OpponentCastCounter + ";" or TriggeredLineFamily.PlayerCastCounter + ";")
        {
            yield return With(line.Replace("you may ", "", StringComparison.Ordinal));
            yield return With(line.Replace("casts a spell", "casts a creature spell", StringComparison.Ordinal));
            var otherCaster = partition == TriggeredLineFamily.OpponentCastCounter + ";" ? "an opponent" : "a player";
            var changedCaster = otherCaster == "an opponent" ? "a player" : "an opponent";
            yield return With(line.Replace(otherCaster, changedCaster, StringComparison.Ordinal));
        }
        if (partition == TriggeredLineFamily.SubtypeCombatHitDraw + ";")
        {
            var subtype = CuriousAltisaurInAGameTests.SubtypeOf(line) == CardSubtype.Dragon ? "Dinosaur" : "Dragon";
            yield return With($"Whenever a {subtype}" + line[line.IndexOf(" you control", StringComparison.Ordinal)..]);
            yield return With(line.Replace("you control", "an opponent controls", StringComparison.Ordinal));
            yield return With(line.Replace("combat damage", "damage", StringComparison.Ordinal));
            yield return With(line.Replace("a player", "a creature", StringComparison.Ordinal));
            yield return With(line.Replace("draw a card", "draw two cards", StringComparison.Ordinal));
        }
        if (partition == TriggeredLineFamily.EntryGoldCounter + ";")
        {
            yield return With(line.Replace("a Dragon", "a Beast", StringComparison.Ordinal));
            yield return With(line.Replace("you control", "an opponent controls", StringComparison.Ordinal));
            yield return With(line.Replace("a gold counter", "two gold counters", StringComparison.Ordinal));
            yield return With(line.Replace("a gold counter", "a charge counter", StringComparison.Ordinal));
            yield return With(line.Replace("^ put", "^ you may put", StringComparison.Ordinal));
        }
        if (partition == TriggeredLineFamily.EntryToughnessLife + ";")
        {
            yield return With(line.Replace("that creature's toughness", "that creature's power", StringComparison.Ordinal));
            yield return With(line.Replace("that creature's toughness", "~'s toughness", StringComparison.Ordinal));
            yield return With(line.Replace("another creature you control", "another creature an opponent controls", StringComparison.Ordinal));
            yield return With(line.Replace("~ or another creature you control", "a creature you control", StringComparison.Ordinal));
            yield return With(line.Replace("another creature", "another land", StringComparison.Ordinal));
        }
        if (partition == TriggeredLineFamily.MandatoryPlayerCastCounter + ";")
        {
            yield return With(line.Replace("^ put", "^ you may put", StringComparison.Ordinal));
            yield return With(line.Replace("a player casts", "an opponent casts", StringComparison.Ordinal));
            yield return With(line.Replace("casts a spell", "casts a creature spell", StringComparison.Ordinal));
            yield return With(line.Replace("on ~", "on target creature", StringComparison.Ordinal));
        }
    }
}

/// <summary>
/// The cells of <see cref="TriggeredLineFamily"/>, each a real game: the baseline plays every reading; control change, three
/// seats and a token copy are sweeps of every card of each partition; the source leaving and the replacement cells have games
/// of each partition.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(TriggeredLineFamily), "family:triggered")]
[CatalogOwner(6488, "row:f798d1511577", "row:8ddb195a8fd3")]
[PlaysFamily(TriggeredLineFamily.FamilyName)]
public sealed class TriggeredLineProofTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("+2/+2", "+3/+2")]
    [InlineData("vigilance", "flying")]
    [InlineData(" other than enchanted creature", "")]
    public async Task AuraEntryProofRejectsAChangedReading(string printedWords, string changedWords)
    {
        var printed = Family.LinesOf("Due Diligence").Single().Reading;
        var mutant = printed with { Parameters = printed.Parameters.Replace(printedWords, changedWords, StringComparison.Ordinal) };
        var proof = Proof();
        using var scene = proof.NewScene();
        proof.Arrange(printed, scene);
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => proof.Play(mutant, scene));
    }

    [Fact]
    public async Task AuraEntryProofRejectsABoostThatOutlastsCleanup()
    {
        var printed = Family.LinesOf("Due Diligence").Single().Reading;
        var frame = TriggeredLineFamily.Frame(printed)!;
        var sequence = Assert.IsType<EffectDef.Sequence>(frame.Effect);
        var pump = Assert.IsType<EffectDef.ModifyPt>(sequence.Steps[0]);
        var grant = Assert.IsType<EffectDef.GrantKeywords>(sequence.Steps[1]);
        var duration = new Majik.Core.Layers.DurationDef.Conditional(
            [new(Majik.Core.Layers.DurationObject.Source, Majik.Core.Layers.DurationState.OnBattlefield)]);
        using var scene = Proof().NewScene();
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => TriggeredLineProof.Play(scene.Game,
            TriggeredWords.Of(TriggeredLineProof.Line(printed)), frame with
            {
                Effect = new EffectDef.Sequence(Seq.Of<EffectDef>(
                    new EffectDef.ModifyPt(pump.Who, pump.Power, pump.Toughness, duration),
                    new EffectDef.GrantKeywords(grant.Who, grant.Keywords, duration))),
            }));
    }

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.Plain), containedFaults: true);

    private static bool IsOfTheProduct(FoundLine line) => Proof().PartitionOf(line.Reading) == WatchedEventPartition.Name;

    /// <summary>The cards the kit plays for their product line.</summary>
    public static TheoryData<string> ProductCards() =>
        [.. WholeCards.WholeCards.Cards.Where(card => Family.LinesOf(card).Any(IsOfTheProduct))];

    // CR 102.2, 102.3: with three opponents, "each opponent" and "an opponent" are not the one other seat. Every game of every
    // line has the four seats, whoever opens it; WholeCardInAGame plays the same cards whole at two.
    [SlicedTheory(CardRows = true)]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(ProductCards))]
    [ExpectsContainedFault]
    public Task EveryPrintedLineOfAProductCardDoesWhatItSaysAtFourSeats(string name) =>
        WholeCards.WholeCards.PlayAtFourSeats(name);

    private const string F = "line." + TriggeredLineFamily.FamilyName;
    private const string Enters = TriggeredLineFamily.Enters;
    private const string Dies = TriggeredLineFamily.Dies;
    private const string Attacks = TriggeredLineFamily.Attacks;
    private const string EntersOrAttacks = TriggeredLineFamily.EntersOrAttacks;
    private const string LandEnters = TriggeredLineFamily.LandEnters;
    private const string ObjectEntersYours = TriggeredLineFamily.ObjectEntersYours;
    private const string ObjectEntersAny = TriggeredLineFamily.ObjectEntersAny;
    private const string ObjectEntersOrSelf = TriggeredLineFamily.ObjectEntersOrSelf;
    private const string Step = TriggeredLineFamily.Step;
    private const string CombatDamage = TriggeredLineFamily.CombatDamage;
    private const string Expend = TriggeredLineFamily.Expend;
    private const string SpellCastDraw = TriggeredLineFamily.SpellCastDraw;
    private const string SpellCastPower = TriggeredLineFamily.SpellCastPower;
    private const string OpponentCastCounter = TriggeredLineFamily.OpponentCastCounter;
    private const string PlayerCastCounter = TriggeredLineFamily.PlayerCastCounter;
    private const string StepIf = TriggeredLineFamily.StepIf;
    private const string EntersIf = TriggeredLineFamily.EntersIf;
    private const string UpkeepLandTokens = TriggeredLineFamily.UpkeepLandTokens;
    private const string OptionalEntersYours = TriggeredLineFamily.OptionalEntersYours;
    private const string OptionalEntersAny = TriggeredLineFamily.OptionalEntersAny;

    private const string OwnerAsYou =
        "#353025607 (Project item): its factory reads \"you\" in the entry as the card's owner.";

    /// <summary>Cards whose line does not hold yet in these games, sorted by name, each value starting with its open item.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Puresteel Paladin"] = OwnerAsYou,
        ["Thalia's Lieutenant"] = OwnerAsYou,
    };

    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName);

    private static TriggeredLineProof Proof() => new();

    public static bool Plays(CardEntity card, PrintedLine line) =>
        WatchedDeathInAGameTests.PlaysLine(card, line)
        && WholeHandRedrawEffectGame.PlaysLine(card, line) && QuotedCreatureTokenEffectGame.PlaysLine(card, line)
        && PlayersDiscardEffectGame.PlaysLine(card, line) && QualifiedLibrarySearchEffectGame.PlaysLine(card, line)
        && MillTriggeredEffectGame.PlaysLine(card, line) && GainLifeInstructionGame.PlaysLine(card, line)
        && ExileGraveyardCardsEffectGame.PlaysLine(card, line)
        && TimedTopPlayEffectGame.PlaysLine(card, line);

    // ── Baseline ────────────────────────────────────────────────────────

    public static TheoryData<string, string?> Readings()
    {
        var data = new TheoryData<string, string?>();
        var proof = Proof();
        foreach (var reading in ProofRunner.For(proof).Cases.Cast<LineReading>())
            if (TriggeredPartitionGame.For(proof.PartitionOf(reading)) is null) data.Add(reading.Parameters, reading.Self);
        return data;
    }

    [Fact]
    public void EveryDiscoveredPartitionHasItsOwnGame()
    {
        TriggeredPartitionGame.PartitionIds.Should()
            .BeEquivalentTo(TriggeredLinePartition.All.SelectMany(partition => partition.Citations));
        foreach (var partition in TriggeredPartitionGame.PartitionIds)
            Assert.NotEmpty(TriggeredPartitionGame.Readings(partition));
    }

    [Fact]
    public async Task TheDamageReceiptProofRejectsChangedEventsRecipientsAndEffects()
    {
        var reading = Family.LinesOf(RipjawRaptorInAGameTests.Raptor).Single().Reading;
        var runner = ProofRunner.For(Proof());
        var mutants = runner.Mutations(reading);
        mutants.Should().OnlyHaveUniqueItems().And.NotContain(reading);
        mutants.Cast<LineReading>().Should().Contain(mutant =>
            mutant.Parameters.Contains("another creature is dealt damage", StringComparison.Ordinal));

        await runner.Baseline(reading);
        (await runner.KillsLineRemoval(reading)).Should().BeTrue();
        foreach (var mutant in mutants)
            (await runner.Kills(reading, mutant)).Should().BeTrue($"the proof rejects {mutant}");
    }

    [Fact]
    public async Task TheAuditDistinguishesBothCoordinatesAndTheSourceInBaseSizeReadings()
    {
        var runner = ProofRunner.For(Proof());
        var readings = new[] { "Bess, Soul Nourisher", "Duskana, the Rage Mother" }
            .SelectMany(name => Family.LinesOf(name)).Select(claim => claim.Reading).ToArray();
        readings.Should().HaveCount(4);
        foreach (var reading in readings)
        {
            var line = TriggeredLineProof.Line(reading);
            var size = PrintedBaseSize.Of(line)!.Value;
            var mutations = runner.Mutations(reading).Cast<LineReading>().ToArray();
            await runner.Baseline(reading);
            (await runner.KillsLineRemoval(reading)).Should().BeTrue(line);
            foreach (var pair in new[] { $"{size.Power + 1}/{size.Toughness}", $"{size.Power}/{size.Toughness + 1}" })
            {
                var expected = PrintedBaseSize.Phrase().Replace(line, $"with base power and toughness {pair}");
                var mutant = Assert.Single(mutations, mutation => TriggeredLineProof.Line(mutation) == expected);
                await runner.Baseline(mutant);
            }
            foreach (var mutant in mutations)
                (await runner.Kills(reading, mutant)).Should().BeTrue(mutant.Parameters);
        }
    }

    [Fact]
    public async Task TheAuditPlaysAndRejectsEveryAdjacentEshkiThreshold()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Eshki, Temur's Roar")!;
        var text = PrintedLines.Of(card).Single(line => line.Number == 1).Text;
        var reading = Family.Read(card, text)!;
        var line = TriggeredLineProof.Line(reading);
        var runner = ProofRunner.For(Proof());
        var mutations = runner.Mutations(reading).Cast<LineReading>().ToArray();

        foreach (var (original, changed) in new[] { (4, 3), (4, 5), (6, 5), (6, 7) })
        {
            var expected = line.Replace($"power is {original} or greater", $"power is {changed} or greater", StringComparison.Ordinal);
            var mutant = mutations.Should().ContainSingle(node => TriggeredLineProof.Line(node) == expected).Which;
            await runner.Baseline(mutant);
            (await runner.Kills(reading, mutant)).Should().BeTrue($"the original proof rejects a {original} to {changed} threshold change");
        }
    }

    [Fact]
    public async Task TheAuditRejectsChangedExpendThresholdAndDamageAmounts()
    {
        var claim = Assert.Single(Family.LinesOf(ExpendOpponentDamageInAGameTests.Slinger));
        var original = claim.Reading;
        var runner = ProofRunner.For(Proof());
        var mutations = runner.Mutations(original).Cast<LineReading>().ToArray();
        foreach (var changed in new[] { "expend 5", "deals 3 damage" })
        {
            var mutant = Assert.Single(mutations, reading => TriggeredLineProof.Line(reading).Contains(changed, StringComparison.Ordinal));
            await runner.Baseline(mutant);
            (await runner.Kills(original, mutant)).Should().BeTrue(changed);
        }
    }

    [Fact]
    public async Task TheAuditRejectsChangedFilteredCastDamageReadings()
    {
        var original = Assert.Single(Family.LinesOf(FirespitterWhelpInAGameTests.Whelp)).Reading;
        var runner = ProofRunner.For(Proof());
        var mutants = runner.Mutations(original).Cast<LineReading>().ToArray();
        mutants.Should().HaveCount(9);
        foreach (var mutant in mutants)
            (await runner.Kills(original, mutant)).Should().BeTrue(mutant.Parameters);
    }

    [Fact]
    public async Task TheAuditDistinguishesEachCreatureCastPumpStat()
    {
        var claim = Family.LinesOf(CreatureCastPumpInAGameTests.Monument)
            .Single(line => Proof().PartitionOf(line.Reading) == TriggeredLineFamily.CreatureCastPump);
        var original = claim.Reading;
        var runner = ProofRunner.For(Proof());
        var mutations = runner.Mutations(original).Cast<LineReading>().ToArray();
        foreach (var changed in new[] { "+3/+2", "+2/+3" })
        {
            var mutant = Assert.Single(mutations, reading => TriggeredLineProof.Line(reading).Contains(changed, StringComparison.Ordinal));
            await runner.Baseline(mutant);
            (await runner.Kills(original, mutant)).Should().BeTrue(changed);
        }
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Enters)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Dies)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Attacks)]
    [ProvesFamily(F, Scenario.Baseline, Partition = EntersOrAttacks)]
    [ProvesFamily(F, Scenario.Baseline, Partition = LandEnters)]
    [ProvesFamily(F, Scenario.Baseline, Partition = ObjectEntersYours)]
    [ProvesFamily(F, Scenario.Baseline, Partition = ObjectEntersAny)]
    [ProvesFamily(F, Scenario.Baseline, Partition = ObjectEntersOrSelf)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Step)]
    [ProvesFamily(F, Scenario.Baseline, Partition = CombatDamage)]
    [ProvesFamily(F, Scenario.Baseline, Partition = TriggeredLineFamily.SubtypeCombatHitDraw)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Expend)]
    [ProvesFamily(F, Scenario.Baseline, Partition = SpellCastDraw)]
    [ProvesFamily(F, Scenario.Baseline, Partition = SpellCastPower)]
    [ProvesFamily(F, Scenario.Baseline, Partition = OpponentCastCounter)]
    [ProvesFamily(F, Scenario.Baseline, Partition = PlayerCastCounter)]
    [ProvesFamily(F, Scenario.Baseline, Partition = TriggeredLineFamily.MandatoryPlayerCastCounter)]
    [ProvesFamily(F, Scenario.Baseline, Partition = TriggeredLineFamily.EntryToughnessLife)]
    [ProvesFamily(F, Scenario.Baseline, Partition = TriggeredLineFamily.EntryGoldCounter)]
    [ProvesFamily(F, Scenario.Baseline, Partition = TriggeredLineFamily.DamageReceivedDraw)]
    [ProvesFamily(F, Scenario.Baseline, Partition = StepIf)]
    [ProvesFamily(F, Scenario.Baseline, Partition = EntersIf)]
    [ProvesFamily(F, Scenario.Baseline, Partition = UpkeepLandTokens)]
    [ProvesFamily(F, Scenario.Baseline, Partition = OptionalEntersYours)]
    [ProvesFamily(F, Scenario.Baseline, Partition = OptionalEntersAny)]
    [ProvesFamily(F, Scenario.Baseline, Partition = TriggeredLineFamily.UpkeepExilePlay)]
    [ProvesFamily(F, Scenario.Baseline, Partition = TriggeredLineFamily.QualifiedAttackStun)]
    [ProvesFamily(F, Scenario.Baseline, Partition = TriggeredLineFamily.EachCombatDouble)]
    [ProvesFamily(F, Scenario.Baseline, Partition = TriggeredLineFamily.ExpendOpponentDamage)]
    [ProvesFamily(F, Scenario.Baseline, Partition = TriggeredLineFamily.FilteredCastOpponentDamage)]
    [ProvesFamily(F, Scenario.Baseline, Partition = TriggeredLineFamily.CreatureCastPump)]
    public async Task Baseline_EveryReadingDoesWhatItsWordsSay(string parameters, string? self) =>
        await ProofRunner.For(Proof()).Baseline(new LineReading(TriggeredLineFamily.FamilyName, parameters, self));

    // ── The per-card game, seated as a scenario says ────────────────────

    /// <summary>Each line the family claims on the card, played by the card itself: its own event, and every permanent as
    /// the words say.</summary>
    internal static async Task Plays(string name, Variant variant)
    {
        if (name is "Bloated Processor" or "Chrome Host Seedshark" or "Essence of Orthodoxy" or "Furnace Gremlin" or "Tangled Skyline")
        {
            await RoleAndIncubateInstructionInAGameTests.PlayTriggered(name, Table.MinimumSeats);
            return;
        }
        var row = EmbeddedCardRepository.Shared.GetByName(name);
        var lines = Family.LinesOf(name).ToArray();
        foreach (var line in lines)
        {
            var triggered = row is null ? null : TriggeredLineFamily.FrameOn(row, line.Reading);
            if (triggered is { When: TriggerDef.HitsCreatureSelf, Effect: EffectDef.FlipCoins })
            {
                await CoinFlipsInAGameTests.PlayDoll("Grizzly Bears", CoinFace.Heads, name, variant);
                await CoinFlipsInAGameTests.PlayDoll("Grizzly Bears", CoinFace.Tails, name, variant);
                await CoinFlipsInAGameTests.PlayDoll("Llanowar Elves", CoinFace.Heads, name, variant);
                continue;
            }
            if (triggered is
                { When: TriggerDef.SpellCast, Effect: EffectDef.FlipCoins { Flipper: Drawers.TriggeringPlayer } })
            {
                Assert.NotEqual(await CoinFlipsInAGameTests.CounterOnLose(CoinFace.Heads, name),
                    await CoinFlipsInAGameTests.CounterOnLose(CoinFace.Tails, name));
                continue;
            }
            if (row is not null && KickedEntryReplacementInAGameTests.IsSweep(TriggeredLineFamily.FrameOn(row, line.Reading)))
            {
                await KickedEntryReplacementInAGameTests.Play(name, Table.MinimumSeats, variant);
                continue;
            }
            if (TeamworkInAGameTests.RecognizesWatcher(triggered))
            {
                using var teamworkGame = Table.New(variant);
                var teamworkTable = Table.Of(teamworkGame);
                await TeamworkInAGameTests.PlayWatcher(teamworkGame, teamworkTable.You, teamworkTable.Put(name),
                    triggered!.When is TriggerDef.BecomesTapped);
                continue;
            }
            if (KickedCastRewardInAGameTests.Reads(triggered))
            {
                using var kickedGame = Table.New(variant, ScenarioKit.Library);
                var kickedTable = Table.Of(kickedGame);
                var watcher = (Permanent)kickedGame.Place(kickedTable.Owner, name);
                if (kickedTable.Owner != kickedTable.You)
                    kickedGame.Services.Effects.Register(ControlEffects.Gain(watcher, kickedTable.You));
                await KickedCastRewardInAGameTests.Play(kickedGame, watcher, 2, kickedTable.You, accept: true, present: true);
                continue;
            }
            if (LinkedCastInAGameTests.ReadsBargainEntry(triggered))
            {
                await LinkedCastInAGameTests.PlayEntry(name, variant, Table.MinimumSeats);
                continue;
            }
            if (row is not null && KickedEntryRewardInAGameTests.Reads(TriggeredLineFamily.FrameOn(row, line.Reading)))
            {
                await KickedEntryRewardInAGameTests.Play(name, variant, Table.MinimumSeats);
                continue;
            }
            using var game = Table.New(variant, ScenarioKit.Library);
            var table = Table.Of(game);
            if (PermanentBanGame.IsDetain(line.Text))
            {
                await PermanentBanGame.PlayDetain(name, line.Text, variant);
                continue;
            }
            if (row is not null && TriggeredLineFamily.FrameOn(row, line.Reading) is { When: TriggerDef.WatchedDamage } damage)
            {
                await WatchedDamagePrintedGames.PlayDeclared(game, name, damage, TriggeredLineProof.Line(line.Reading));
                continue;
            }
            if (row is not null && TriggeredLineFamily.FrameOn(row, line.Reading) is { } departure
                && DepartureConditionCardGame.Plays(departure))
            {
                IsolatePrintedTrigger(game, line, lines);
                await DepartureConditionCardGame.PlayCard(game, table, name, departure);
                continue;
            }
            if (row is not null && TriggeredLineFamily.FrameOn(row, line.Reading) is { } frame
                && (BoundTokenTriggerCardGame.Plan(game, table, row, frame)
                    ?? LandAndTurnFactTriggerCardGame.Plan(game, table, row, frame)) is { } play)
            {
                IsolatePrintedTrigger(game, line, lines);
                await play();
                continue;
            }
            if (WatchedDeathInAGameTests.IsCountedSelfDeath(line.Reading))
            {
                IsolatePrintedTrigger(game, line, lines);
                await WatchedDeathInAGameTests.PlayCountedSelfDeath(game, table, name, line.Reading);
                continue;
            }
            if (TriggeredPartitionGame.For(Proof().PartitionOf(line.Reading)) is { } partition)
            {
                await partition.PlayCard(game, table, name);
                continue;
            }
            if (TriggeredLineProof.IsQualifiedAttackStun(line.Reading))
            {
                await QualifiedAttackStunGame.VerifyAttack(game, table.You, table.Foe, table.Put(name), fires: true, counters: 1);
                continue;
            }
            if (TriggeredLineProof.IsEachCombatDouble(line.Reading))
            {
                await EachCombatDoubleInAGameTests.Verify(game, table.Put(name), table.You, table.Foe);
                continue;
            }
            if (Proof().PartitionOf(line.Reading) == TriggeredLineFamily.SubtypeCombatHitDraw)
            {
                await CuriousAltisaurInAGameTests.PlayHits(game, table.You, table.Foe, table.Put(name),
                    CuriousAltisaurInAGameTests.SubtypeOf(TriggeredLineProof.Line(line.Reading)));
                continue;
            }
            if (Proof().PartitionOf(line.Reading) == TriggeredLineFamily.EntryGoldCounter)
            {
                await DragonsHoardInAGameTests.PlayEntries(game, table.You, table.Foe, table.Put(name));
                continue;
            }
            if (Proof().PartitionOf(line.Reading) == TriggeredLineFamily.EntryToughnessLife)
            {
                await VerdantSunsAvatarInAGameTests.PlayEntries(game, table.You, table.Foe, () => Entry(game, table, name));
                continue;
            }
            if (Proof().PartitionOf(line.Reading) == TriggeredLineFamily.DamageReceivedDraw)
            {
                await RipjawRaptorInAGameTests.Verify(game, table.You, table.Foe, table.Put(name));
                continue;
            }
            if (Proof().PartitionOf(line.Reading) == TriggeredLineFamily.ExpendOpponentDamage)
            {
                await ExpendOpponentDamageInAGameTests.Verify(game, table.You, table.Put(name),
                    ExpendOpponentDamageInAGameTests.Expected(line.Reading));
                continue;
            }
            if (Proof().PartitionOf(line.Reading) == TriggeredLineFamily.FilteredCastOpponentDamage)
            {
                await FirespitterWhelpInAGameTests.Verify(game, table.You, table.Put(name));
                continue;
            }
            if (Proof().PartitionOf(line.Reading) == TriggeredLineFamily.CreatureCastPump)
            {
                game.SetTurn(table.You);
                await CreatureCastPumpInAGameTests.Verify(game, table.You, table.Put(name),
                    CreatureCastPumpInAGameTests.Expected(line.Reading));
                continue;
            }
            var words = TriggeredLineProof.IsUpkeepExilePlay(line.Reading)
                ? null : TriggeredWords.Of(TriggeredLineProof.Line(line.Reading));
            IsolatePrintedTrigger(game, line, lines);
            if (words?.EntersItself == true)
            {
                await TriggeredLineGames.Play(game, table.You, table.Foe, words, () => Entry(game, table, name), null);
                continue;
            }
            var source = CreatureAuraEnchantGame.PlaceSource(game, table, name);
            if (words is null)
                await CountOnLuckInAGameTests.VerifyUpkeep(game, table.You);
            else
                await TriggeredLineGames.Play(game, table.You, table.Foe, words, null, source);
        }
    }

    // Isolate the printed line before entry or copying: its event can itself fire a sibling's ability (CR 603.2).
    internal static void IsolatePrintedTrigger(TestGame game, FoundLine line, IReadOnlyList<FoundLine> lines)
    {
        // A generated card can have a sibling entry trigger proved by another family, such as scry.
        var printed = EmbeddedCardRepository.Shared.GetByName(line.Card);
        if (printed is not null && TriggeredLineFamily.FrameOn(printed, line.Reading) is { } selected
            && NamedCardFactory.DeclaredDefinitionOf(line.Card)?.Faces is [var face]
            && face.Abilities.OfType<TriggeredAbilityDef>().Contains(selected))
        {
            game.Services.Triggers.AddAbilitySuppression(line, ability => ability is TriggeredAbility
                { Program: TriggerProgram.FrameProgram program, Source: ICard source } && source.Name == line.Card
                && program.Frame != selected);
            return;
        }
        // A legacy source can fire a different target prompt as a result of the tap. The claimed line
        // keeps its own target specification, and this game measures it without the separate trigger (CR 603.2).
        if (printed is not null && TriggeredLineFamily.FrameOn(printed, line.Reading) is
            { Effect: EffectDef.Instructions joined, Targets: [var target] } && OrderedSteps.HasPermanentRider(joined))
        {
            game.Services.Triggers.AddAbilitySuppression(line, ability => ability is TriggeredAbility
                { Source: ICard source, TargetRequests: [var request] } && source.Name == line.Card
                && request.Description != target.Description);
        }
        var siblings = lines.Where(other => other != line).Select(other => TriggeredLineFamily.Frame(other.Reading)).ToArray();
        if (siblings.Length > 0)
            game.Services.Triggers.AddAbilitySuppression(line, ability => ability is TriggeredAbility
                { Program: TriggerProgram.FrameProgram program } && siblings.Contains(program.Frame));
    }

    // The card comes onto your battlefield now: yours from your hand, another player's taken (CR 110.2), or a token copy of
    // theirs (CR 707.2).
    internal static Permanent Entry(TestGame game, Table table, string name)
    {
        using var scope = game.Game.EnterScope();
        var row = EmbeddedCardRepository.Shared.GetByName(name);
        var enchants = AuraEnchant.Clause(row?.OracleText);
        var needsOpposingHost = enchants == "creature an opponent controls";
        var needsCreatureHost = enchants == "creature" && row?.OracleText?.Contains("suspect enchanted creature", StringComparison.Ordinal) == true;
        var landAttachment = row is not null && AttachedCombatRestrictionInAGameTests.EnchantsALand(row)
            ? AuraEntry.AttachedTo(game.Place(table.You, "Forest")) : null;
        if (table.Variant == Variant.Copy)
        {
            var mark = game.Services.Triggers.PendingCount;
            var staged = landAttachment is null && !needsOpposingHost && !needsCreatureHost ? table.Stage(name) : EnterFor(table.Owner);
            game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(mark));
            var copy = Majik.Core.Tokens.TokenFactory.CreateCopies(staged, table.You, zones: game.Services.Zones,
                auraEntry: AttachmentFor(table.You)).Single();
            game.Services.Zones.MoveCard(staged, ZoneType.Battlefield, ZoneType.Exile);
            return copy;
        }
        return EnterFor(table.You);

        // A copy with this enchant restriction may need a different host from the original (CR 303.4f).
        AuraEntry? AttachmentFor(Player controller) => needsOpposingHost
            ? AuraEntry.AttachedTo(game.Place(game.Players.First(player => player != controller), "Grizzly Bears"))
            : needsCreatureHost ? AuraEntry.AttachedTo(game.Place(controller, "Grizzly Bears")) : landAttachment;

        Permanent EnterFor(Player controller)
        {
            var card = (Permanent)game.Place(table.Owner, name, ZoneType.Hand);
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, controller, auraEntry: AttachmentFor(controller));
            return card;
        }
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Enters)]
    [InlineData(Dies)]
    [InlineData(Attacks)]
    [InlineData(EntersOrAttacks)]
    [InlineData(LandEnters)]
    [InlineData(ObjectEntersYours)]
    [InlineData(ObjectEntersAny)]
    [InlineData(ObjectEntersOrSelf)]
    [InlineData(Step)]
    [InlineData(CombatDamage)]
    [InlineData(Expend)]
    [InlineData(StepIf)]
    [InlineData(EntersIf)]
    [InlineData(SpellCastDraw)]
    [InlineData(SpellCastPower)]
    [InlineData(OpponentCastCounter)]
    [InlineData(PlayerCastCounter)]
    [InlineData(OptionalEntersYours)]
    [InlineData(OptionalEntersAny)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Enters)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Dies)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Attacks)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = EntersOrAttacks)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = LandEnters)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = ObjectEntersYours)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = ObjectEntersAny)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = ObjectEntersOrSelf)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Step)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = CombatDamage)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Expend)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = SpellCastDraw)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = SpellCastPower)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = OpponentCastCounter)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = PlayerCastCounter)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = StepIf)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = EntersIf)]
    [InlineData(UpkeepLandTokens)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = UpkeepLandTokens)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = OptionalEntersYours)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = OptionalEntersAny)]
    [InlineData(SelfTriggerCreatureTokenRow.Name)]
    public Task ControlChange_EveryCard_IsTheTakersAbility(string partition) =>
        partition == PlayerCastCounter ? SweepAncient(Variant.ControlChange)
            : Proof().Sweep(partition, Variant.ControlChange, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Enters)]
    [InlineData(Dies)]
    [InlineData(Attacks)]
    [InlineData(EntersOrAttacks)]
    [InlineData(LandEnters)]
    [InlineData(ObjectEntersYours)]
    [InlineData(ObjectEntersAny)]
    [InlineData(ObjectEntersOrSelf)]
    [InlineData(Step)]
    [InlineData(CombatDamage)]
    [InlineData(Expend)]
    [InlineData(StepIf)]
    [InlineData(EntersIf)]
    [InlineData(SpellCastDraw)]
    [InlineData(SpellCastPower)]
    [InlineData(OpponentCastCounter)]
    [InlineData(PlayerCastCounter)]
    [InlineData(OptionalEntersYours)]
    [InlineData(OptionalEntersAny)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Enters)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Dies)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Attacks)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = EntersOrAttacks)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = LandEnters)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = ObjectEntersYours)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = ObjectEntersAny)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = ObjectEntersOrSelf)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Step)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = CombatDamage)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Expend)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = SpellCastDraw)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = SpellCastPower, Wording = "each opponent")]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = OpponentCastCounter)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = PlayerCastCounter)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = StepIf)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = EntersIf)]
    [InlineData(UpkeepLandTokens)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = UpkeepLandTokens)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = OptionalEntersYours)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = OptionalEntersAny)]
    [InlineData(TriggeredLineFamily.CreatureCastPump)]
    [InlineData(SelfTriggerCreatureTokenRow.Name)]
    public Task ThreeSeats_EveryCard_WorksForTheThirdSeat(string partition) =>
        partition == PlayerCastCounter ? SweepAncient(Variant.ThreeSeats)
            : Proof().Sweep(partition, Variant.ThreeSeats, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Enters)]
    [InlineData(Dies)]
    [InlineData(Attacks)]
    [InlineData(EntersOrAttacks)]
    [InlineData(LandEnters)]
    [InlineData(ObjectEntersYours)]
    [InlineData(ObjectEntersAny)]
    [InlineData(ObjectEntersOrSelf)]
    [InlineData(Step)]
    [InlineData(CombatDamage)]
    [InlineData(Expend)]
    [InlineData(StepIf)]
    [InlineData(EntersIf)]
    [InlineData(SpellCastDraw)]
    [InlineData(SpellCastPower)]
    [InlineData(OpponentCastCounter)]
    [InlineData(PlayerCastCounter)]
    [InlineData(OptionalEntersYours)]
    [InlineData(OptionalEntersAny)]
    [ProvesFamily(F, Scenario.Copy, Partition = Enters)]
    [ProvesFamily(F, Scenario.Copy, Partition = Dies)]
    [ProvesFamily(F, Scenario.Copy, Partition = Attacks)]
    [ProvesFamily(F, Scenario.Copy, Partition = EntersOrAttacks)]
    [ProvesFamily(F, Scenario.Copy, Partition = LandEnters)]
    [ProvesFamily(F, Scenario.Copy, Partition = ObjectEntersYours)]
    [ProvesFamily(F, Scenario.Copy, Partition = ObjectEntersAny)]
    [ProvesFamily(F, Scenario.Copy, Partition = ObjectEntersOrSelf)]
    [ProvesFamily(F, Scenario.Copy, Partition = Step)]
    [ProvesFamily(F, Scenario.Copy, Partition = CombatDamage)]
    [ProvesFamily(F, Scenario.Copy, Partition = Expend)]
    [ProvesFamily(F, Scenario.Copy, Partition = SpellCastDraw)]
    [ProvesFamily(F, Scenario.Copy, Partition = SpellCastPower)]
    [ProvesFamily(F, Scenario.Copy, Partition = OpponentCastCounter)]
    [ProvesFamily(F, Scenario.Copy, Partition = PlayerCastCounter)]
    [ProvesFamily(F, Scenario.Copy, Partition = StepIf)]
    [ProvesFamily(F, Scenario.Copy, Partition = EntersIf)]
    [InlineData(UpkeepLandTokens)]
    [ProvesFamily(F, Scenario.Copy, Partition = UpkeepLandTokens)]
    [ProvesFamily(F, Scenario.Copy, Partition = OptionalEntersYours)]
    [ProvesFamily(F, Scenario.Copy, Partition = OptionalEntersAny)]
    [InlineData(SelfTriggerCreatureTokenRow.Name)]
    public Task Copy_EveryCard_HasTheAbilityAsAToken(string partition) =>
        partition == PlayerCastCounter ? SweepAncient(Variant.Copy)
            : Proof().Sweep(partition, Variant.Copy, Plays, output);

    // ── The trigger is on the card as built ─────────────────────────────

    // #6312: a claimed line is one construction installs. Every card the family claims is built by the deck's route: a card
    // built from its definition or its text carries the line's frame once, and no card carries more triggered abilities
    // than it prints. This includes hand-written factories for every playable card.
    [Fact]
    public void EveryClaimedCard_IsBuiltWithItsTrigger_Once()
    {
        var wrong = new List<string>();
        foreach (var claim in Family.All())
        {
            using var game = new TestGame();
            var card = game.Game.CreateCard(game.Alice, claim.Card);
            var row = EmbeddedCardRepository.Shared.GetByName(claim.Card)!;
            var installed = card.Abilities.OfType<TriggeredAbility>().Where(a => a.KeywordName is null).ToArray();
            var printed = PrintedLines.Of(row).Count(l => l.Number > 0 && PrintedTrigger.IsMatch(l.Text));
            if (installed.Length > printed) wrong.Add($"{claim.Card}: {installed.Length} triggered abilities for {printed} lines");
            // A keyword the card does not print is as wrong as a trigger it does not print.
            foreach (var keyword in card.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword).Distinct()
                         .Where(k => !PrintsKeyword(row, k)))
                wrong.Add($"{claim.Card}: has {keyword}, which it does not print");
            // Only unfinished hand-built cards can still have a legacy trigger (#6318).
            // Proving the last line puts the factory under the same check as a definition.
            if (Proof().PartitionOf(claim.Reading) != CombatDamage
                && CardRecords.UnprovedOf(claim.Card) is not null && ImplementedCardNames.HasRealFactory(claim.Card)
                && NamedCardFactory.DeclaredDefinitionOf(claim.Card) is null) continue;
            var frame = TriggeredLineFamily.Frame(claim.Reading)!;
            // Written by hand before the frame read its line, and spelled another way: the same event, and the games above
            // play what it does. A linked exile (CR 607.2a) is the line's frame, marked by the face.
            var mine = installed.Count(a => a.CarriesOnlyItsProgram && a.Program is TriggerProgram.FrameProgram program
                && (claim.Card == HandSpelled ? program.Frame.When == frame.When && program.Frame.Targets == frame.Targets : ExileLinkage.Unlinked(program.Frame) == frame));
            if (mine != 1) wrong.Add($"{claim.Card}: the frame of '{claim.Text}' is installed {mine} times");
        }

        wrong.Should().BeEmpty();
    }

    private const string HandSpelled = "Fang of the Pack";

    [Fact]
    public void AProtectionLinePrintsEachOfItsOwnQualities()
    {
        var card = new CardEntity
        {
            Name = "Protection Fixture",
            TypeLine = "Creature",
            OracleText = "Protection from blue and from Wizards",
        };
        PrintsKeyword(card, "Protection from blue").Should().BeTrue();
        PrintsKeyword(card, "Protection from Wizards").Should().BeTrue();
        PrintsKeyword(card, "Protection from red").Should().BeFalse();
    }

    private static bool PrintsKeyword(CardEntity card, string keyword)
    {
        const string protection = "Protection from ";
        if (!keyword.StartsWith(protection, StringComparison.OrdinalIgnoreCase))
            return card.OracleText?.Contains(PrintedAs(keyword), StringComparison.OrdinalIgnoreCase) == true;

        // CR 702.16g: a single printed line can give several individual protection keywords.
        var quality = keyword[protection.Length..];
        var family = new IntrinsicColorProtectionFamily();
        return PrintedLines.Of(card).Any(line =>
            family.Read(card, line.Text) is { } reading && family.Define(reading) is { } abilities
                ? abilities.Any(ability => string.Equals(quality, ability switch
                {
                    ColorProtectionDef color => color.Color.ToString(),
                    ProtectionDef other => other.Text,
                    _ => null,
                }, StringComparison.OrdinalIgnoreCase))
                : line.Text.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }

    // The words of the two markers that are no keyword of the rules.
    private static string PrintedAs(string keyword) => keyword switch
    {
        "Unblockable" => "can't be blocked",
        "Uncounterable" => "can't be countered",
        "AttacksEachCombat" => "attacks each combat",
        "CantBlock" => "can't block",
        "CanBlockOnlyFlying" => "can block only creatures with flying",
        "OpeningHandLeyline" => "If this card is in your opening hand",
        _ => keyword,
    };

    private Task SweepAncient(Variant variant) => ScenarioSweep.Run(PlayerCastCounter,
        [OptionalCastCountersInAGameTests.Ancient], variant,
        (_, cell) => OptionalCastCountersInAGameTests.PlayAncient(cell), output);

    private static readonly Regex PrintedTrigger = new(@"^(?:[^—]+ — )?(?:When|Whenever|At) ");

    // ── The source gone before the ability resolves ─────────────────────

    // CR 113.7a, 400.7, 608.2h: the ability resolves anyway; "it" is no longer anything, a host is remembered, and a change
    // that lasts while the source is there never starts (CR 611.2b). Every distinct reading of each partition.
    [Theory]
    [InlineData(Enters)]
    [InlineData(Dies)]
    [InlineData(Attacks)]
    [InlineData(EntersOrAttacks)]
    [InlineData(LandEnters)]
    [InlineData(ObjectEntersYours)]
    [InlineData(ObjectEntersAny)]
    [InlineData(ObjectEntersOrSelf)]
    [InlineData(Step)]
    [InlineData(CombatDamage)]
    [InlineData(Expend)]
    [InlineData(StepIf)]
    [InlineData(SpellCastDraw)]
    [InlineData(SpellCastPower)]
    [InlineData(OpponentCastCounter)]
    [InlineData(PlayerCastCounter)]
    [InlineData(OptionalEntersYours)]
    [InlineData(OptionalEntersAny)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Enters)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Dies)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Attacks)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = EntersOrAttacks)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = LandEnters)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = ObjectEntersYours)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = ObjectEntersAny)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = ObjectEntersOrSelf)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Step)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = CombatDamage)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Expend)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = SpellCastDraw)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = SpellCastPower)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = OpponentCastCounter)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = PlayerCastCounter)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = StepIf)]
    [InlineData(UpkeepLandTokens)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = UpkeepLandTokens)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = OptionalEntersYours)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = OptionalEntersAny)]
    public async Task LastKnownInformation_TheSourceLeavesWithTheAbilityWaiting(string partition)
    {
        var proof = Proof();
        var readings = proof.PoolReadings.Where(r => proof.PartitionOf(r) == partition).ToArray();
        readings.Should().NotBeEmpty();
        foreach (var reading in readings)
        {
            using var game = Table.New(deck: ScenarioKit.Library);
            var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
            var play = () => TriggeredLineProof.Play(game, words, TriggeredLineFamily.Frame(reading), sourceLeaves: true);
            await play.Should().NotThrowAsync(reading.Parameters);
            if (partition != EntersOrAttacks) continue;
            // The other of its two events, by a source that was already there.
            using var second = Table.New(deck: ScenarioKit.Library);
            var attack = () => TriggeredLineProof.Play(second, words with { Trigger = "Whenever ~ attacks" },
                TriggeredLineFamily.Frame(reading), sourceLeaves: true);
            await attack.Should().NotThrowAsync(reading.Parameters);
        }
    }

    // ── Replacements ────────────────────────────────────────────────────

    [Fact]
    [ProvesFamily(F, Scenario.Replacement, Partition = UpkeepLandTokens)]
    public async Task Replacement_DoublingSeasonDoublesUpkeepLandTokens()
    {
        const string name = "Dragonmaster Outcast";
        var line = Family.LinesOf(name).Single(l => Proof().PartitionOf(l.Reading) == UpkeepLandTokens);
        var (minimumLands, token) = TriggeredWords.Of(TriggeredLineProof.Line(line.Reading)).UpkeepLandToken!.Value;
        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        await ScenarioKit.PutReplacement(game, table.You, "Doubling Season");
        await TriggeredUpkeepIf.VerifyLandToken(game, table.You, table.Foe, table.Put(name), minimumLands, token,
            sourceLeaves: false, created: 2);
    }

    [Fact]
    [ProvesFamily(F, Scenario.Replacement, Partition = SpellCastDraw)]
    public async Task Replacement_DredgeReplacesTheCastTriggerDraw()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.Place(you, "Beast Whisperer");
        var imp = game.Place(you, "Stinkweed Imp", ZoneType.Graveyard);
        var milled = you.Zones.Library.GetCards().Take(5).ToArray();
        game.Script(you).QueueYesNo(true);

        var creature = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(you, "1G");
        (await game.CastAsync(you, creature)).Should().BeTrue();
        await game.ResolveAsync();

        you.Zones.Hand.GetCards().Should().Equal([imp]);
        you.Zones.Graveyard.GetCards().Should().Contain(milled);
    }

    // CR 614.1, 122.6: a replacement of counters applies to what the ability places.
    [Theory]
    [InlineData("Restless Bivouac", Attacks)]
    [InlineData("Bristly Bill, Spine Sower", LandEnters)]
    [InlineData("Advocate of the Beast", Step)]
    [InlineData("Falkenrath Marauders", CombatDamage)]
    [InlineData("Wandertale Mentor", Expend)]
    [InlineData("Eshki, Temur's Roar", SpellCastPower)]
    [InlineData("Taurean Mauler", OpponentCastCounter)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Attacks)]
    [ProvesFamily(F, Scenario.Replacement, Partition = LandEnters)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Step)]
    [ProvesFamily(F, Scenario.Replacement, Partition = CombatDamage)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Expend)]
    [ProvesFamily(F, Scenario.Replacement, Partition = SpellCastPower)]
    [ProvesFamily(F, Scenario.Replacement, Partition = OpponentCastCounter)]
    public async Task Replacement_DoublingSeasonDoublesTheCounters(string name, string partition)
    {
        var line = Family.LinesOf(name).Single(l => Proof().PartitionOf(l.Reading) == partition);
        var words = TriggeredWords.Of(TriggeredLineProof.Line(line.Reading));
        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        await ScenarioKit.PutReplacement(game, table.You, "Doubling Season");
        words.Counters.Should().BePositive($"{name} places counters");
        var doubled = words with { Doubler = table.You };
        if (words.EntersItself)
            await TriggeredLineGames.Play(game, table.You, table.Foe, doubled, () => Entry(game, table, name), null);
        else
            await TriggeredLineGames.Play(game, table.You, table.Foe, doubled, null, table.Put(name));
    }

    // CR 614.1c, 614.12, 603.6a: a permanent made to enter tapped is the same entry, so every reading triggers for the same
    // permanents and no others; and what the ability places is doubled (CR 614.1a, 122.6). Every reading of each partition.
    [Theory]
    [InlineData(ObjectEntersYours)]
    [InlineData(ObjectEntersAny)]
    [InlineData(ObjectEntersOrSelf)]
    [InlineData(OptionalEntersYours)]
    [InlineData(OptionalEntersAny)]
    [ProvesFamily(F, Scenario.Replacement, Partition = ObjectEntersYours)]
    [ProvesFamily(F, Scenario.Replacement, Partition = ObjectEntersAny)]
    [ProvesFamily(F, Scenario.Replacement, Partition = ObjectEntersOrSelf)]
    [ProvesFamily(F, Scenario.Replacement, Partition = OptionalEntersYours)]
    [ProvesFamily(F, Scenario.Replacement, Partition = OptionalEntersAny)]
    public async Task Replacement_AnEntryMadeTappedStillTriggers_AndWhatItPlacesIsDoubled(string partition)
    {
        var proof = Proof();
        var readings = proof.PoolReadings.Where(r => proof.PartitionOf(r) == partition).ToArray();
        readings.Should().NotBeEmpty();
        foreach (var reading in readings)
        {
            using var game = Table.New(deck: ScenarioKit.Library);
            await ScenarioKit.PutReplacement(game, game.Bob, "Thalia, Heretic Cathar");
            EntersTapped(game, game.Alice);
            await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
            var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
            await TriggeredLineProof.Play(game, words with { Doubler = game.Alice }, TriggeredLineFamily.Frame(reading));
        }
    }

    // The replacement is in force: a creature of the affected player enters tapped.
    private static void EntersTapped(TestGame game, Player player)
    {
        var bear = (Permanent)game.Enter(player, "Grizzly Bears");
        bear.IsTapped.Should().BeTrue("creatures your opponents control enter tapped");
        game.Leave(bear, ZoneType.Exile);
        game.Services.Triggers.PendingCount.Should().Be(0);
    }

    // CR 614.6, 700.4, 603.2: exiled instead of dying, or with its counters' placement replaced by nothing, there is no
    // event and no trigger.
    [Fact]
    [ProvesFamily(F, Scenario.Replacement, Partition = Enters)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Dies)]
    [ProvesFamily(F, Scenario.Replacement, Partition = EntersOrAttacks)]
    public async Task Replacement_WhatReplacesTheEventLeavesNothingToTrigger()
    {
        var proof = Proof();
        var dies = proof.PoolReadings.First(r => proof.PartitionOf(r) == Dies);
        using (var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library))
        {
            await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
            var words = TriggeredWords.Of(TriggeredLineProof.Line(dies));
            var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
                CardDefinition.Creature("Fixture Source", "", 3, 8).WithAbility(TriggeredLineFamily.Frame(dies)!).Build(), game.Alice));

            DiesDrawProof.Kill(game, source);

            game.Services.Triggers.PendingCount.Should().Be(0, $"an exiled creature did not die: {words.Trigger}");
            source.Zone.Should().Be(ZoneType.Exile);
        }

        // CR 614.12, 603.6a: an entry replaced by a tapped one still triggers an unqualified entry ability.
        foreach (var reading in proof.PoolReadings.Where(r => proof.PartitionOf(r) == Enters))
        {
            using var game = Table.New(deck: ScenarioKit.Library);
            await ScenarioKit.PutReplacement(game, game.Bob, "Thalia, Heretic Cathar");
            EntersTapped(game, game.Alice);
            var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
            await TriggeredLineProof.Play(game, words, TriggeredLineFamily.Frame(reading),
                entryReplacedWithTapped: words.EntersUntapped);
        }

        // Doubling Season again: the entry and the attack are two firings, each doubled where it places counters, and a
        // line that only changes what is there is as it was.
        foreach (var reading in proof.PoolReadings.Where(r => proof.PartitionOf(r) == EntersOrAttacks))
        {
            using var game = Table.New(deck: ScenarioKit.Library);
            await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
            var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
            await TriggeredLineProof.Play(game, words with { Doubler = game.Alice }, TriggeredLineFamily.Frame(reading));
        }
    }
}
