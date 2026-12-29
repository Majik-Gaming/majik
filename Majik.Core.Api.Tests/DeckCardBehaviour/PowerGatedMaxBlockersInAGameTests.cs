using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(PowerGatedMaxBlockersFamily.FamilyName)]
public sealed class PowerGatedMaxBlockersInAGameTests
{
    private const string Troll = "Challenger Troll";
    private const string Large = "Rumbling Baloth";
    private const string Small = "Hill Giant";

    private static readonly PowerGatedMaxBlockersFamily Family = new();

    public static bool Selects(CardEntity card) => card.Name == Troll
        || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        && PrintedLines.Of(card).Any(line => Family.Read(card, line) is not null);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
    {
        PlayCap(name);
        return Task.CompletedTask;
    });

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public void AGroupCapFollowsLivePowerAndControlWithinTheSameDeclaration(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = Table.SeatAtLeast(seats);
            PlayCap(name);
        }
    }

    private static void PlayCap(string name)
    {
        using var game = Table.New();
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(row).Single(line => Family.Read(row, line) is not null);
        var match = Regex.Match(line.Text, @"with power (\d+) or greater", RegexOptions.CultureInvariant);
        var threshold = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var source = (Permanent)game.Place(game.Alice, name);
        var large = (Permanent)game.Place(game.Alice, Large);
        var small = (Permanent)game.Place(game.Alice, Small);
        var defender = game.Players[^1];
        var blockers = new[] { (Permanent)game.Place(defender, "Grizzly Bears"), (Permanent)game.Place(defender, "Hill Giant") };
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(large, threshold - 4, 0));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(small, threshold - 4, 0));
        var request = new BlockRequest(defender, [source, large, small], blockers, game.Services.Effects);

        Assert.Equal(source.GetEffectivePower() >= threshold, request.Check(TwoBlockers(source, blockers)) is not null);
        Assert.NotNull(request.Check(TwoBlockers(large, blockers)));
        Assert.Null(request.Check(TwoBlockers(small, blockers)));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(small, 1, 0));
        Assert.NotNull(request.Check(TwoBlockers(small, blockers)));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(large, -1, 0));
        Assert.Null(request.Check(TwoBlockers(large, blockers)));
        game.Services.Effects.Register(ControlEffects.Gain(source, defender));
        Assert.Null(request.Check(TwoBlockers(small, blockers)));
    }

    [Fact]
    public void LureRequiresOnlyOneBlockAndMenaceWithTheCapAllowsNone()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Troll);
        var attacker = (Permanent)game.Place(game.Alice, Large);
        attacker.AddAbility(new KeywordAbility("MustBeBlockedByAllAble", attacker, game.Alice));
        var blockers = new[] { (Permanent)game.Place(game.Bob, "Grizzly Bears"), (Permanent)game.Place(game.Bob, "Hill Giant") };
        var request = new BlockRequest(game.Bob, [attacker], blockers, game.Services.Effects);
        Assert.Equal(1, request.RequirementsToObey);
        Assert.Null(request.Check(request.Default));
        var tooMany = TwoBlockers(attacker, blockers);
        Assert.Single(request.Repair(tooMany).Blockers);
        Assert.NotNull(request.Check(BlockPlan.None));

        game.Services.Effects.Register(AbilityEffects.Grant(attacker, "Menace"));
        Assert.Empty(CombatDeclarationRules.LegalBlocks([attacker], blockers, game.Services.Effects));
        Assert.Equal(0, request.RequirementsToObey);
        Assert.NotNull(request.Check(tooMany));
        Assert.Null(request.Check(BlockPlan.None));

        game.Services.Effects.Register(AbilityEffects.LoseAll(source));
        Assert.Equal(2, request.RequirementsToObey);
        Assert.Null(request.Check(tooMany));
        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(2, request.Default.Blockers.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DefendersDeclareTheirOwnBlocksAndReplayPreservesThem(bool tableGame)
    {
        var table = Position();
        using var game = table.Facade;
        var large = table.In(table.Alice, ZoneType.Battlefield, Large);
        var small = table.In(table.Alice, ZoneType.Battlefield, Small);
        var bear = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var smallDefender = tableGame ? table.Carol : table.Bob;
        var ox = table.In(smallDefender, ZoneType.Battlefield, "Yoked Ox");
        var wall = table.In(smallDefender, ZoneType.Battlefield, "Wall of Omens");
        table.AttackAnswer = prompt => prompt.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand([new(large.InstanceId, table.Bob.Id), new(small.InstanceId, smallDefender.Id)]) : null;
        table.Blocks.AddRange([(bear.InstanceId, large.InstanceId), (ox.InstanceId, small.InstanceId), (wall.InstanceId, small.InstanceId)]);
        var defendersSeen = new HashSet<Guid>();
        GameSnapshot? checkpoint = null;
        table.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(DeclareBlockersCommand)))
            {
                defendersSeen.Add(prompt.PlayerId);
                var rules = Assert.IsAssignableFrom<IReadOnlyCollection<Majik.Core.Api.Dtos.AttackerBlockRuleDto>>(prompt.AttackerBlockRules);
                if (prompt.PlayerId == table.Bob.Id)
                    Assert.Equal(1, Assert.Single(rules, rule => rule.AttackerId == large.InstanceId).MaxBlockers);
                if (prompt.PlayerId == smallDefender.Id)
                {
                    var uncapped = Assert.Single(rules, rule => rule.AttackerId == small.InstanceId);
                    Assert.Null(uncapped.MaxBlockers);
                    Assert.DoesNotContain(nameof(uncapped.MaxBlockers), JsonSerializer.Serialize(uncapped));
                }
                if (tableGame) Assert.Single(rules);
            }
            if (game.CurrentPhase == StepStateType.DeclareBlockers && prompt.PlayerId == table.Alice.Id
                && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                checkpoint ??= game.SaveSnapshot();
        };
        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal(tableGame ? 2 : 1, defendersSeen.Count);
        Assert.Contains(bear, table.Bob.Zones.Graveyard.CardsView);
        Assert.NotNull(checkpoint);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(checkpoint))!;
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var combat = restored.Game.Combat!;
        var restoredLarge = (Permanent)restored.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Large);
        var restoredSmall = (Permanent)restored.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Small);
        Assert.Equal("Grizzly Bears", Assert.Single(combat.BlockersOf(restoredLarge)).Name);
        Assert.Equal(new[] { "Wall of Omens", "Yoked Ox" }, combat.BlockersOf(restoredSmall).Select(card => card.Name).Order());
        Assert.Equal(1, CombatDeclarationRules.MaxBlockers(restoredLarge));
        Assert.Null(CombatDeclarationRules.MaxBlockers(restoredSmall));

        var fork = GameStateCloner.Clone(restored.Seats);
        var forkedLarge = (Permanent)fork.CardMap[restoredLarge.InstanceId];
        Assert.Equal(1, CombatDeclarationRules.MaxBlockers(forkedLarge));
        Assert.Single(forkedLarge.Controller!.Game!.Combat!.BlockersOf(forkedLarge));

        LiveTable Position()
        {
            var attacker = new Seat(Battlefield: [Troll, Large, Small]);
            var first = new Seat(Battlefield: ["Grizzly Bears", "Wall of Omens", "Yoked Ox"]);
            var second = new Seat(Battlefield: ["Wall of Omens", "Yoked Ox"]);
            var position = tableGame ? LiveTable.Create(attacker, first, second, new Seat()) : LiveTable.Create(attacker, first);
            position.KeepOpeningHands = true;
            position.Seed = 34875;
            return position;
        }
    }

    [Theory]
    [InlineData("{0}", true)]
    [InlineData("Choose one —\n• {0}", false)]
    [InlineData("Station\n3+ | {0}", false)]
    [InlineData("This creature has “\n{0}\n”", false)]
    public void TheThresholdIsAWholeOrdinaryParagraph(string pattern, bool supported)
    {
        var original = EmbeddedCardRepository.Shared.GetByName(Troll)!;
        var line = PrintedLines.Of(original).Single(line => line.Number == 1).RecordText;
        var card = new CardEntity { Name = Troll, TypeLine = original.TypeLine, Layout = "normal", OracleText = string.Format(pattern, line) };
        var family = new PowerGatedMaxBlockersFamily();
        var reading = family.Read(card, line);
        Assert.Equal(supported, reading is not null);
        if (reading is not null) Assert.Equal(line, family.TryRender(reading));
    }

    private static BlockPlan TwoBlockers(Permanent attacker, Permanent[] blockers) =>
        new([new(blockers[0], attacker), new(blockers[1], attacker)]);
}
