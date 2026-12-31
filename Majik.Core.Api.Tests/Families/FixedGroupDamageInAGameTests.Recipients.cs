using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedGroupDamageInAGameTests
{
    [Theory]
    [InlineData("{T}: It deals 1 damage to each creature with flying.")]
    [InlineData("{T}: This creature deals X damage to each creature with flying.")]
    [InlineData("{T}: This creature deals 1 damage to each creature that player controls.")]
    [InlineData("{T}: This creature deals 1 damage to each creature with flying and its controller.")]
    [InlineData("{T}: This creature deals 1 damage to each creature with flying if you control a Swamp.")]
    [InlineData("{T}: This creature deals 1 damage to each creature without flying and each target player.")]
    public void AGroupActivationNeedsAnExactRecipientAndBoundSource(string line)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = line };
        Assert.Null(new SimpleActivationFamily().Read(card, line));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FlameSweepExemptsOnlyTheCastersCurrentFlyers(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var spell = PutGenerated(game, "Flame Sweep");
        var spare = (Permanent)game.Place(game.Alice, "Serra Angel");
        var ground = (Permanent)game.Place(game.Alice, "Hill Giant");
        var enemyFlyer = (Permanent)game.Place(game.Bob, "Serra Angel");
        var enemyGround = (Permanent)game.Place(game.Bob, "Hill Giant");
        var ignored = game.Place(game.Bob, "Sol Ring");
        var small = game.Place(game.Bob, "Grizzly Bears");
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRR");
        Assert.True(await game.CastAsync(game.Alice, spell));
        game.Services.Effects.Register(AbilityEffects.Grant(ground, "Flying"));
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(spare, "Flying"));
        await game.ResolveAsync();

        Assert.Equal(0, ground.MarkedDamage);
        Assert.Equal(2, spare.MarkedDamage);
        Assert.Equal(2, enemyFlyer.MarkedDamage);
        Assert.Equal(2, enemyGround.MarkedDamage);
        Assert.Equal(ZoneType.Graveyard, small.Zone);
        Assert.Equal(4, hits.Count);
        Assert.DoesNotContain(hits, hit => hit.TargetCard == ignored);
        Assert.All(hits, hit => Assert.Same(spell, hit.SourceCard));
    }
    [Fact]
    public async Task FlameSweepCanBeCastOnAnEmptyBoard()
    {
        using var game = new TestGame();
        var spell = PutGenerated(game, "Flame Sweep");
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "RRR");

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Empty(hits);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData("Ashen Firebeast", 1)]
    [InlineData("Harbinger of the Hunt", 2)]
    [InlineData("Scourge of Kher Ridges", 2)]
    public void TheExistingFlyingSweepsKeepTheirReading(string name, int activations)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var narrow = new ActivatedFlyingSweepFamily();
        var shared = new SimpleActivationFamily();
        var owned = PrintedLines.Of(card).Where(line => narrow.Read(card, line) is not null).ToArray();

        Assert.Equal(activations, owned.Length);
        Assert.All(owned, line => Assert.Null(shared.Read(card, line)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreaturePlaneswalkerTakesOneHitWithBothResults(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var assault = PutGenerated(game, "Dragonback Assault");
        var dual = CardDefinition.Creature("Fixture Duelist", "", 2, 5).WithType(CardType.Planeswalker).Build();
        var planeswalker = (Permanent)game.Place(game.Bob, DefinitionBuild.Build(dual, game.Bob));
        planeswalker.Counters.Add(CounterType.Loyalty, 6);
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRRRGU");
        Assert.True(await game.CastAsync(game.Alice, assault));
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.Same(planeswalker, hit.TargetCard);
        Assert.Equal(3, hit.Amount);
        Assert.Equal(3, planeswalker.MarkedDamage);
        Assert.Equal(3, planeswalker.Counters.Count(CounterType.Loyalty));
    }

    [Fact]
    public Task DragonbackAssaultPlaysEachTriggeredLineInACopy() =>
        TriggeredLineProofTests.Plays("Dragonback Assault", Variant.Copy);

    [Theory]
    [InlineData("Cinderslash Ravager", "each creature your opponents control")]
    [InlineData("Goblin Shrine", "each Goblin creature")]
    [InlineData("Oros, the Avenger", "each nonwhite creature")]
    public async Task WatchedSweepsPlayTheirPrintedReadingAndKillItsMutants(string name, string group)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(card), line => line.Text.Contains(group, StringComparison.Ordinal));
        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(card, line));
        var runner = ProofRunner.For(new TriggeredLineProof());

        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutation in runner.Mutations(reading).Cast<LineReading>())
            Assert.True(await runner.Kills(reading, mutation), mutation.Parameters);
    }

    [Theory]
    [InlineData(2, true, true)]
    [InlineData(4, true, true)]
    [InlineData(4, true, false)]
    [InlineData(4, false, false)]
    public async Task OrosOffersOnlyAnAffordableSweepAndSparesWhiteCreatures(int seats, bool canPay, bool accepts)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        var oros = (Permanent)PutGenerated(game, "Oros, the Avenger");
        var white = game.Place(game.Bob, "White Knight");
        var nonwhite = game.Place(game.Bob, "Grizzly Bears");
        var ownNonwhite = game.Place(game.Alice, "Llanowar Elves");
        game.AddMana(game.Alice, "RRRRWB");
        Assert.True(await game.CastAsync(game.Alice, oros));
        await game.ResolveAsync();
        Assert.True(oros.HasEffectiveKeyword("Flying"));
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        if (canPay)
        {
            game.Place(game.Alice, "Plains");
            game.Script(game.Alice).QueueYesNo(accepts);
        }
        oros.ClearSummoningSickness();
        var foe = game.Players[^1];
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(oros, foe)]));
        var damage = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(14, foe.LifeTotal);
        Assert.Equal(canPay ? 1 : 0, decisions.Entries.Count(entry => entry.Decision is YesNo { Offer: not null }));
        var sweep = accepts ? ZoneType.Graveyard : ZoneType.Battlefield;
        Assert.Equal(sweep, nonwhite.Zone);
        Assert.Equal(sweep, ownNonwhite.Zone);
        Assert.Equal(ZoneType.Battlefield, white.Zone);
        Assert.Equal(ZoneType.Battlefield, oros.Zone);
        var hits = damage.Where(hit => hit.DamageType == DamageType.Ability).ToArray();
        Assert.Equal(accepts ? 2 : 0, hits.Length);
        Assert.All(hits, hit => Assert.Equal(3, hit.Amount));
    }

}
