using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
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

}
