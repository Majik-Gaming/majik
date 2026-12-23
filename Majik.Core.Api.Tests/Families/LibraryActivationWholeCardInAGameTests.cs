using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every printed line of each playable card with a scry, surveil or mill activation, seen to have its effect in a
/// real game: the keyword, the mana, the land that enters tapped, the static bonus, the trigger and the activation
/// (CR 113.1). A line whose words have no check here fails.</summary>
[Trait("Category", "Guard")]
public sealed partial class LibraryActivationWholeCardInAGameTests
{
    private static readonly SimpleActivationFamily Family = new();

    private static readonly string[] Partitions =
        [SimpleInstructionRows.Scry, SimpleInstructionRows.Surveil, SimpleInstructionRows.Mill, SimpleInstructionRows.EachPlayerMills];

    [GeneratedRegex(@" *\([^()]*\)")]
    private static partial Regex Reminder();

    [GeneratedRegex(@": (Scry|Surveil|Mill|Each player mills) ")]
    private static partial Regex Activation();

    [GeneratedRegex(@"^\{T\}: Add \{(?<first>[WUBRGC])\}(?: or \{(?<second>[WUBRGC])\})?\.$")]
    private static partial Regex ForMana();

    private static IEnumerable<string> Playable() => Family.PlayedCards()
        .Where(name => Family.LinesOf(name).Any(found => Partitions.Contains(Family.PartitionOf(found.Reading))))
        .Where(name => CardImplementation.RefusalOf(name) is null);

    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var name in Playable()) data.Add(name);
        return data;
    }

    [Fact]
    public void TheCardsAreThoseThisFamilyCompletes() => Playable().Should().Contain(
        ["Viscera Seer", "Umbral Collar Zealot", "Skull Prophet", "Lorehold Campus", "Prismari Campus", "Quandrix Campus",
            "Silverquill Campus", "Witherbloom Campus", "Grim Bauble", "Coastal Bulwark", "Darksteel Pendant",
            "Ghoulcaller's Bell", "Whetstone"]);

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task EveryPrintedLineHasItsEffect(string name)
    {
        var lines = FamilyCards.PoolLines().Single(pair => pair.Card.Name == name).Lines
            .Select(line => Reminder().Replace(line.RecordText, "").Trim()).Where(line => line.Length > 0).ToArray();
        lines.Should().NotBeEmpty();
        foreach (var line in lines)
        {
            switch (line)
            {
                case "Defender": await Defender(name); break;
                case "Haste": await Haste(name); break;
                case "Flying": await Flying(name); break;
                case "Indestructible": await Indestructible(name); break;
                case "This land enters tapped.": await EntersTapped(name); break;
                case "This creature gets +2/+0 as long as you control an Island.": IslandBonus(name); break;
                case "When this artifact enters, target creature an opponent controls gets -2/-2 until end of turn.":
                    await ShrinksAnOpponentsCreature(name); break;
                case var mana when ForMana().Match(mana) is { Success: true } made:
                    await AddsMana(name, made.Groups["first"].Value, made.Groups["second"].Value); break;
                case var activated when Activation().IsMatch(activated): await Activated(name, activated); break;
                default: Assert.Fail($"{name}: '{line}' has no check"); break;
            }
        }
    }

    private static (TestGame Game, Table Table) Open()
    {
        var game = Table.New(Variant.ThreeSeats);
        // A whole turn draws, and a draw from an empty library loses (CR 704.5b).
        foreach (var seat in game.Players)
            for (var i = 0; i < 3; i++) game.Place(seat, "Island", ZoneType.Library);
        return (game, Table.Of(game));
    }

    private static async Task Activated(string name, string line)
    {
        var (game, table) = Open();
        using var opened = game;
        var source = table.Put(name);
        var run = new SimpleActivationGame(game, table.You, source, line);
        run.Arrange();
        var ability = run.Ability();
        ability.Should().NotBeNull($"{name} has the ability its line prints");
        (await run.ActivateAsync(ability!)).Should().BeTrue(line);
        run.CheckPaid();
        await game.ResolveAsync();
        run.Check();
    }

    private static async Task Defender(string name)
    {
        var (game, table) = Open();
        using var opened = game;
        var card = table.Put(name);
        card.ClearSummoningSickness();
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, table.You, [card]);
        fought.Attacked(card).Should().BeFalse($"{name} has defender (CR 702.3b)");
    }

    private static async Task Haste(string name)
    {
        var (game, table) = Open();
        using var opened = game;
        var card = (Permanent)game.Enter(table.You, name);
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, table.You, [card]);
        fought.Attacked(card).Should().BeTrue($"{name} has haste (CR 702.10b)");
    }

    private static async Task Flying(string name)
    {
        var (game, table) = Open();
        using var opened = game;
        var card = table.Put(name);
        card.ClearSummoningSickness();
        var bears = (Permanent)game.Place(table.Foe, "Grizzly Bears");
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, table.You, [card], (bears, card));
        fought.Attacked(card).Should().BeTrue();
        fought.Blocks.Should().BeEmpty($"{name} has flying (CR 702.9b)");
        fought.AcknowledgeFlyingRefusal(table.Foe, "Grizzly Bears", name);
    }

    private static async Task Indestructible(string name)
    {
        var (game, table) = Open();
        using var opened = game;
        var card = table.Put(name);
        // An artifact beside it with no such word is destroyed by the same spell.
        var other = (Permanent)game.Place(table.You, "Crystal Ball");
        foreach (var target in new[] { card, other })
        {
            await ScenarioKit.Cast(game, table.Foe, "Disenchant", "1W", target);
            await game.ResolveAsync();
        }

        other.Zone.Should().Be(ZoneType.Graveyard);
        card.Zone.Should().Be(ZoneType.Battlefield, $"{name} is indestructible (CR 702.12b)");
    }

    private static async Task EntersTapped(string name)
    {
        var (game, table) = Open();
        using var opened = game;
        var land = game.Place(table.You, name, ZoneType.Hand);
        game.SetTurn(table.You);
        (await game.ActAsync(table.You, new PriorityAction.PlayLand(land))).Should().BeTrue();
        ((Permanent)land).IsTapped.Should().BeTrue();
    }

    private static async Task AddsMana(string name, string first, string second)
    {
        string[] printed = second.Length > 0 ? [first, second] : [first];
        var (probe, at) = Open();
        using var probed = probe;
        var abilities = at.Put(name).Abilities.OfType<IManaAbility>().Count();
        var made = new List<string>();
        for (var i = 0; i < abilities; i++)
        {
            var (game, table) = Open();
            using var opened = game;
            var source = table.Put(name);
            source.ClearSummoningSickness();
            var ability = source.Abilities.OfType<IManaAbility>().ElementAt(i);
            (await game.ActAsync(table.You, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();
            source.IsTapped.Should().BeTrue();
            var pool = table.You.ManaPool;
            pool.Total.Should().Be(1);
            made.Add(pool.White > 0 ? "W" : pool.Blue > 0 ? "U" : pool.Black > 0 ? "B" : pool.Red > 0 ? "R"
                : pool.Green > 0 ? "G" : "C");
        }

        made.Should().BeEquivalentTo(printed, $"{name} adds what it prints (CR 605.1a)");
    }

    private static void IslandBonus(string name)
    {
        var (game, table) = Open();
        using var opened = game;
        var card = (Creature)table.Put(name);
        var printed = card.GetEffectivePower();
        var toughness = card.GetEffectiveToughness();
        game.Place(table.Foe, "Island");
        card.GetEffectivePower().Should().Be(printed, "an opponent's Island is not one you control (CR 109.5)");
        var island = game.Place(table.You, "Island");
        (card.GetEffectivePower(), card.GetEffectiveToughness()).Should().Be((printed + 2, toughness));
        game.Leave(island, ZoneType.Graveyard);
        card.GetEffectivePower().Should().Be(printed);
    }

    private static async Task ShrinksAnOpponentsCreature(string name)
    {
        var (game, table) = Open();
        using var opened = game;
        var mine = (Creature)game.Place(table.You, "Wall of Omens");
        var theirs = (Creature)game.Place(table.Foe, "Wall of Omens");
        game.Script(table.You).QueueTargets([theirs]);
        game.Enter(table.You, name);
        await game.ResolveAsync();
        (theirs.GetEffectivePower(), theirs.GetEffectiveToughness()).Should().Be((-2, 2));
        (mine.GetEffectivePower(), mine.GetEffectiveToughness()).Should().Be((0, 4));
        await game.RunTurnAsync(table.You);
        theirs.GetEffectiveToughness().Should().Be(4, "until end of turn (CR 514.2)");
    }
}
