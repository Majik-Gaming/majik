using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.AttackPermissionProof;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(AttackPermissionThisTurnFamily.FamilyName)]
[CatalogOwner(typeof(AttackPermissionThisTurnFamily), "family:attack-permission-this-turn",
    "row:9cb4aac38d76", "row:abca40235b41", "row:ee52d7fa55fc", "row:22077ac9d15a")]
// The line paid by tapping a Merfolk (Majik-Gaming/majik#6325).
[CatalogOwner(6325, "row:4447287e0aab")]
public sealed class AttackPermissionProofTests(ITestOutputHelper output)
{
    private const string WarMachine = "Vodalian War Machine";
    private static readonly AttackPermissionThisTurnFamily Family = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = ImmutableDictionary<string, string>.Empty;
    private static readonly string[] Unlocked =
    [
        "Krotiq Nestguard", "Mirror Wall", "Mobile Fort", "Returned Phalanx", "Roving Keep", "Walking Wall",
        "Wall of One Thousand Cuts", "Wall of Wonder",
    ];

    public static TheoryData<string, string, int, int> Cards => new()
    {
        { "Krotiq Nestguard", "{2}{G}", 4, 4 },
        { "Mirror Wall", "{W}", 3, 4 },
        { "Mobile Fort", "{3}", 3, 5 },
        { "Returned Phalanx", "{1}{U}", 3, 3 },
        { "Roving Keep", "{7}", 7, 7 },
        { "Walking Wall", "{3}", 3, 5 },
        { "Wall of One Thousand Cuts", "{W}", 3, 5 },
        { "Wall of Wonder", "{2}{U}{U}", 5, 1 },
    };

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EachCardAttacksInARealGame(string name, string cost, int power, int toughness) =>
        Plays(name, cost, power, toughness, Variant.Plain);

    [Fact]
    public Task UnderChangedControl() => Sweep(Variant.ControlChange);

    [Fact]
    public Task AsATokenCopy() => Sweep(Variant.Copy);

    [Fact]
    public Task WithThreeSeats() => Sweep(Variant.ThreeSeats);

    private static async Task Sweep(Variant variant)
    {
        foreach (var row in Cards)
            await Plays((string)row[0]!, (string)row[1]!, (int)row[2]!, (int)row[3]!, variant);
    }

    private static async Task Plays(string name, string cost, int power, int toughness, Variant variant)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var (you, foe) = (table.You, table.Foe);
        game.SetTurn(you);
        game.Place(you, "Forest", ZoneType.Library);
        var wall = table.Put(name);
        var bystander = table.Put("Wall of Stone");
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(row).Single(l => l.Text.Contains(AttackPermissionEffectFamily.Words));
        var ability = Ability(wall);
        ability.Label.Should().Be(line.Text);
        ability.Definition.Should().Be(Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, row, out _));
        var plan = Attack(wall, foe);
        Request(game, you).Eligible.Should().NotContain(wall);
        Request(game, you).Check(plan).Should().NotBeNull();
        (await game.ActivateAsync(you, ability)).Should().BeFalse("the pool cannot pay the printed cost");

        CombatRestrictionGames.PayMana(game, you, cost);
        (await game.ActivateAsync(you, ability)).Should().BeTrue();
        you.ManaPool.Total.Should().Be(0);
        Assert.True(BlockLegality.DefenderStopsAttack(wall));
        await game.ResolveAsync();

        CombatAbilities.HasDefender(wall).Should().BeTrue();
        Request(game, you).Eligible.Should().Contain(wall).And.NotContain(bystander);
        Request(game, you).Check(plan).Should().BeNull();
        Request(game, you).Repair(plan).Attackers.Should().Equal(plan.Attackers);
        wall.GetEffectivePower().Should().Be(power);
        wall.GetEffectiveToughness().Should().Be(toughness);

        var bear = (Permanent)game.Place(foe, "Grizzly Bears");
        (Permanent, Permanent)[] blocks = [];
        if (name == "Roving Keep")
        {
            CombatAbilities.HasTrample(wall).Should().BeTrue();
            var blocker = (Permanent)game.Place(foe, "Mons's Goblin Raiders");
            blocks = [(blocker, wall)];
        }
        if (name == "Wall of One Thousand Cuts")
        {
            CombatAbilities.HasFlying(wall).Should().BeTrue();
            BlockLegality.CanBlock(bear, wall, out _).Should().BeFalse("a ground creature cannot block it");
        }

        var fought = await CombatKeywordLinesInAGameTests.Fight(game, you, [wall], blocks);
        fought.Refused.Should().BeEmpty();
        fought.Attacked(wall).Should().BeTrue();
        fought.DealtBy(wall, foe).Should().Be(power - blocks.Length);
        BlockLegality.DefenderStopsAttack(wall).Should().BeTrue("CR 514.2");
        CombatAbilities.HasTrample(wall).Should().BeFalse();
        wall.GetEffectivePower().Should().Be(int.Parse(row.Power!, System.Globalization.CultureInfo.InvariantCulture));
        wall.GetEffectiveToughness().Should().Be(int.Parse(row.Toughness!, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>CR 302.6, 702.3b: a Merfolk that arrived this turn is tapped for it, and the Machine attacks.</summary>
    [Theory]
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.Copy)]
    [InlineData(Variant.ThreeSeats)]
    internal async Task TheWarMachineAttacksAfterAMerfolkIsTapped(Variant variant)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var (you, foe) = (table.You, table.Foe);
        game.SetTurn(you);
        var machine = table.Put(WarMachine);
        var line = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(WarMachine)!)
            .Single(l => l.Text.Contains(AttackPermissionEffectFamily.Words));
        var ability = machine.Abilities.OfType<ActivatedAbility>().Single(a => a.Label == line.Text);
        (await game.ActivateAsync(you, ability)).Should().BeFalse("there is no Merfolk to tap");

        var merfolk = (Permanent)game.Place(you, "Merfolk of the Pearl Trident");
        merfolk.HasSummoningSickness = true;
        (await game.ActivateAsync(you, ability)).Should().BeTrue();
        merfolk.IsTapped.Should().BeTrue();
        await game.ResolveAsync();

        Request(game, you).Eligible.Should().Contain(machine);
        Request(game, you).Check(Attack(machine, foe)).Should().BeNull();
    }

    [Fact]
    public void ExactlyTheFourRowsRoundTripThroughTheirFramesAndCitations()
    {
        var hits = FamilyCards.PoolLines().SelectMany(row => row.Lines.Select(line =>
            (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText)))).Where(hit => hit.Reading is not null).ToArray();
        // Vodalian War Machine's line is read; its dies trigger keeps the card out (Majik-Gaming/majik#6325).
        hits.Select(hit => hit.Card.Name).Should().BeEquivalentTo(Unlocked.Append(WarMachine));
        var owned = CatalogOwnerAttribute.Discover([Family], [typeof(AttackPermissionProofTests)]).Entries
            .Select(e => e.Key).Where(key => key.StartsWith("row:", StringComparison.Ordinal));
        hits.SelectMany(hit => RowNormaliser.Rows(hit.Line, [hit.Card.Name]))
            .Select(row => "row:" + RowNormaliser.RowId(row.Row)).Distinct().Should().BeEquivalentTo(owned);
        foreach (var (card, line, reading) in hits)
        {
            Family.TryRender(reading!).Should().Be(line.RecordText);
            Family.Uncite(Family.Cite(reading!), card).Should().Be(reading);
            Family.Define(reading!)!.Value.Should().ContainSingle().Which.Should().Be(
                Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, card, out _));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheEightCardsArePlayableAndOtherShapesRemainRefused(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        string[] deferred =
        [
            "Assault Formation", "Dark Maze", "Glade Watcher", "Hightide Hermit", "Nivix Cyclops", "Prismari Pledgemage",
            "Stalked Researcher", "Territorial Witchstalker", "The Pride of Hull Clade",
            "Vodalian War Machine", "Wakestone Gargoyle", "Walking Bulwark",
        ];
        // Skyclave Squid and Steelclad Spirit have a triggered permission (#6296, #6546), outside this activated family.
        var refused = CardPlayability.RefusedIn(Unlocked.Append("Skyclave Squid").Append("Steelclad Spirit").Concat(deferred), repo, seats);
        refused.Select(r => r.Name).Should().BeEquivalentTo(deferred);
        foreach (var item in refused)
        {
            item.Reason.Should().NotBeNullOrWhiteSpace();
            output.WriteLine($"{item.Name}: {item.Reason}");
        }
        foreach (var name in deferred.Except([WarMachine]).Append("Fight or Flight").Append("Skyclave Squid").Append("Steelclad Spirit"))
        {
            var card = repo.GetByName(name)!;
            PrintedLines.Of(card).Should().OnlyContain(line => Family.Read(card, line.RecordText) == null);
        }
    }
}
