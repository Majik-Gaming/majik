using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Tests.Combat;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #5694 — melee (CR 702.121). The count is read from the combat's declaration
/// history (CR 508.6); every line of the pool that says melee is one of the
/// known shapes; and a triggered keyword is built in one place
/// (<see cref="KeywordTriggers"/>).
/// </summary>
[Trait("Category", "Guard")]
public sealed class MeleeGuardTests(ITestOutputHelper output)
{
    // ── The declaration history ─────────────────────────────────────────

    private static TestGame Table() => new(carol: new(), dave: new());

    private static Creature Attacker(TestGame table) => table.Place(table.Alice, new Creature("Attacker", "", 2, 2));

    private static IReadOnlyList<Guid> Counted(TestGame table, Player? you = null) =>
        table.Game.Combat!.OpponentsAttackedBy(you ?? table.Alice);

    [Fact] // G1
    public void PlayersAreCounted_NotCreatures()
    {
        using var table = Table();
        LiveAttack.Declare(table.Alice, table.Bob, Attacker(table), Attacker(table), Attacker(table));

        Counted(table).Should().Equal(table.Bob.Id);
    }

    [Fact] // G2
    public async Task PlaneswalkersAndBattlesCountNobody()
    {
        using var table = Table();
        table.Script(table.Alice).QueueChoice(_ => [table.Carol]);
        var battle = (Permanent)await table.EnterAsync(table.Alice, "Invasion of Gobakhan // Lightshield Array");
        var walker = table.Place(table.Bob, new Planeswalker("Walker", "", 3));
        LiveAttack.Declare(table.Alice, walker, Attacker(table));
        LiveAttack.Declare(table.Alice, battle, Attacker(table));

        table.Game.Combat!.Attacks.Should().HaveCount(2);
        Counted(table).Should().BeEmpty();
    }

    [Fact] // G3
    public void ACreaturePutAttackingCountsNobody()
    {
        using var table = Table();
        LiveAttack.Begin(table.Alice).PutAttacking(Attacker(table), AttackTarget.Player(table.Bob));

        table.Game.Combat!.Attacks.Should().ContainSingle();
        Counted(table).Should().BeEmpty();
    }

    [Fact] // G4
    public void AnEarlierCombatIsNotCounted()
    {
        using var table = Table();
        LiveAttack.Declare(table.Alice, table.Bob, Attacker(table));
        LiveAttack.End(table.Alice);
        LiveAttack.Declare(table.Alice, table.Carol, Attacker(table));

        Counted(table).Should().Equal(table.Carol.Id);
    }

    [Fact] // G5
    public void AnAttackerThatHasGoneStillCounts()
    {
        using var table = Table();
        var removed = Attacker(table);
        var died = Attacker(table);
        LiveAttack.Declare(table.Alice, table.Bob, removed);
        LiveAttack.Declare(table.Alice, table.Carol, died);
        using (table.Game.EnterScope())
        {
            removed.RemoveFromCombat();
            table.Services.Zones.MoveCard(died, ZoneType.Battlefield, ZoneType.Graveyard, table.Alice);
        }

        table.Game.Combat!.Attacks.Should().BeEmpty();
        Counted(table).Should().BeEquivalentTo([table.Bob.Id, table.Carol.Id]);
    }

    [Fact] // G6
    public void APlayerWhoHasLeftStillCounts()
    {
        using var table = Table();
        var bob = table.Bob;
        LiveAttack.Declare(table.Alice, bob, Attacker(table));
        using (table.Game.EnterScope()) table.Game.Leave(bob, LeaveReason.Conceded);

        Counted(table).Should().Equal(bob.Id);
    }

    [Fact] // G7
    public void APlayerWhoIsNotAttackingAttackedNobody()
    {
        using var table = Table();
        LiveAttack.Declare(table.Alice, table.Bob, Attacker(table));

        Counted(table, table.Bob).Should().BeEmpty();
        Counted(table, table.Carol).Should().BeEmpty();
    }

    // ── The pool (G8) ───────────────────────────────────────────────────

    private enum Shape
    {
        Printed,
        StaticGroupGrant,
        ConditionalGrant,
        TimedGroupGain,
        TimedTargetedGain,
    }

    /// <summary>Each shape's proof. Shrink-only: a shape with none refuses its implemented cards.</summary>
    private static readonly Dictionary<Shape, string> Proofs = new()
    {
        [Shape.Printed] = nameof(MeleeInAGameTests.CountsEachOpponentAttackedOnce_NotCreaturesAndNotPlaneswalkers),
        [Shape.StaticGroupGrant] = nameof(MeleeInAGameTests.TwoInstancesEachGiveTheBonus),
        [Shape.ConditionalGrant] = nameof(MeleeInAGameTests.AConditionalGrantGivesMeleeOnlyWhileItsConditionHolds),
        [Shape.TimedGroupGain] = nameof(MeleeInAGameTests.ATimedGroupGainTriggersThatTurnOnly),
        [Shape.TimedTargetedGain] = nameof(MeleeInAGameTests.ATimedTargetedGainTriggers),
    };

    /// <summary>Every card of the pool that says melee, with its own name not counted.</summary>
    private static readonly string[] Inventory =
    [
        "Adriana, Captain of the Guard", "Custodi Soulcaller", "Depthshaker Titan", "Deputized Protester",
        "Drogskol Reinforcements", "Fang of the Pack", "Ferocious Colonist", "Glory to the Empire!",
        "Grenzo's Ruffians", "Menagerie Liberator", "Skyhunter Strike Force", "Tifa, Martial Artist",
        "Titania, Proud Pummeler", "Vivien's Stampede", "Wings of the Guard", "Wulfgar of Icewind Dale",
    ];

    private static Shape? Classify(string line)
    {
        var words = Regex.Replace(line, @"\s*\([^)]*\)", "").Trim().TrimEnd('.');
        if (Regex.IsMatch(words, @"^([A-Z][a-z ]+, )*[Mm]elee(, [a-z ]+)*$")) return Shape.Printed;
        if (Regex.IsMatch(words, @"[Aa]s long as .*\bha(s|ve)\b.*\bmelee\b")) return Shape.ConditionalGrant;
        if (Regex.IsMatch(words, @"\b[Tt]arget\b[^.]*\bgains?\b[^.]*\bmelee\b[^.]*until end of turn"))
            return Shape.TimedTargetedGain;
        if (Regex.IsMatch(words, @"\bgains?\b[^.]*\bmelee\b[^.]*until end of turn|[Uu]ntil end of turn[^.]*\bgains?\b[^.]*\bmelee\b"))
            return Shape.TimedGroupGain;
        if (Regex.IsMatch(words, @"\bha(s|ve)\b[^.]*\bmelee\b")) return Shape.StaticGroupGrant;
        return null;
    }

    private static IEnumerable<(string Card, string Line)> MeleeLines()
    {
        foreach (var card in EmbeddedCardRepository.Shared.Search(q: null, implementedOnly: false, limit: int.MaxValue))
        {
            var texts = card.Faces.Count > 0
                ? card.Faces.Select(f => (f.Name, f.OracleText))
                : [(card.Name, card.OracleText)];
            foreach (var (name, text) in texts)
                foreach (var line in (text ?? "").Replace(name, "~", StringComparison.Ordinal).Split('\n'))
                    if (Regex.IsMatch(line, @"\bmelee\b", RegexOptions.IgnoreCase))
                        yield return (card.Name, line);
        }
    }

    [Fact]
    public void EveryMeleeLineOfThePool_IsAKnownShape()
    {
        var lines = MeleeLines().ToList();
        foreach (var group in lines.GroupBy(l => Classify(l.Line)))
            output.WriteLine($"{group.Key?.ToString() ?? "?"}: {string.Join("; ", group.Select(l => l.Card))}");

        lines.Where(l => Classify(l.Line) is null).Should().BeEmpty("classify the line");
        lines.Select(l => l.Card).Distinct().Should().BeEquivalentTo(Inventory, "a new melee card is classified here");
        foreach (var proof in Proofs.Values)
            typeof(MeleeInAGameTests).GetMethod(proof).Should().NotBeNull();
    }

    [Fact]
    public void EveryImplementedMeleeCard_HasItsPrintedTriggersAndAProvedShape()
    {
        var implemented = EmbeddedCardRepository.Shared
            .Search(q: null, implementedOnly: true, limit: int.MaxValue)
            .Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var cards = MeleeLines().Where(l => implemented.Contains(l.Card)).ToLookup(l => l.Card, l => Classify(l.Line));

        foreach (var card in cards)
        {
            card.Where(shape => shape is null || !Proofs.ContainsKey(shape.Value)).Should().BeEmpty(card.Key);
            using var table = new TestGame();
            table.Game.CreateCard(table.Alice, card.Key).Abilities.OfType<TriggeredAbility>()
                .Count(t => t.KeywordName == "Melee")
                .Should().Be(card.Count(shape => shape == Shape.Printed), card.Key);
        }
        output.WriteLine($"{cards.Count} implemented melee cards");
    }

    /// <summary>Built as a game builds it, every card that prints melee has its trigger,
    /// implemented or not (CR 702.121a).</summary>
    [Fact]
    public void EveryPrintedMeleeCard_IsBuiltWithOneTrigger()
    {
        var printed = MeleeLines().Where(l => Classify(l.Line) == Shape.Printed).Select(l => l.Card).Distinct().ToList();
        printed.Should().HaveCount(13);
        foreach (var name in printed)
        {
            using var table = new TestGame();
            table.Game.CreateCard(table.Alice, name).Abilities.OfType<TriggeredAbility>()
                .Count(t => t.KeywordName == "Melee").Should().Be(1, name);
        }
    }

    // ── One builder (G9) ────────────────────────────────────────────────

    /// <summary>The calls of a keyword trigger's own builder outside <see cref="KeywordTriggers"/>, by file and builder.
    /// Melee and battle cry have none. The factories that wire exalted with their own reading of the combat (Ardent
    /// Plea, Cathedral of War, the Hierarchs) or grant its instances (Sublime Archangel) only shrink: the count is
    /// compared with main (<see cref="Ratchet"/>).</summary>
    private static Dictionary<string, int> Builders(Ratchet.ITree tree) =>
        tree.MatchingFiles("Majik.Core", @"(Melee|Exalted|BattleCry)\.Build")
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal)
                && !path.EndsWith("/KeywordTriggers.cs", StringComparison.Ordinal))
            .SelectMany(path => (tree.Read(path) ?? "").Split('\n')
                .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                .SelectMany(line => Regex.Matches(line, @"\b(Melee|Exalted|BattleCry)\.Build\b"))
                .Select(match => $"{path}:{match.Groups[1].Value}"))
            .GroupBy(key => key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

    [Fact]
    public void ATriggeredKeywordIsBuiltInOnePlace()
    {
        var calls = Builders(Ratchet.Working);
        output.WriteLine(string.Join("\n", calls.Select(kv => $"{kv.Key} {kv.Value}")));

        calls.Keys.Where(key => !key.EndsWith(":Exalted", StringComparison.Ordinal))
            .Should().BeEmpty("use KeywordTriggers.Build");
        Ratchet.Rises("keyword-trigger-builders", Builders).Should().BeEmpty("use KeywordTriggers.Build");
    }
}
