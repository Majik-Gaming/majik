using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Mana;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>What counts as Treasure mana spent on the cast (CR 106.3, 601.2h), and whose cast it was.</summary>
public sealed partial class PrintedClassTreasureCastGameTests
{
    // CR 118.9, 601.2f: a tax on a spell cast without paying its mana cost is still mana spent to cast it.
    [Theory]
    [InlineData(true, 18)]
    [InlineData(false, 20)]
    public async Task ATaxOnAFreeCastQualifiesOnlyWhenATreasurePaysIt(bool treasure, int life)
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        game.Place(game.Alice, "Sphere of Resistance");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Exile);
        ExilePlayPermission.Grant(bears, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        await Tap(game, game.Alice, treasure ? Treasure(game, game.Alice)
            : (Permanent)game.Place(game.Alice, "Mountain"), ManaColor.Red);

        var way = CastOptions.Candidates(game.Alice, game.Context()).Single(option => ReferenceEquals(option.Card, bears));
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(bears, [], AlternativeCost: way.Alternative)))
            .Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("the tax took the one mana");
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield);
        Lives(game).Should().Equal(20, life, life);
    }

    // CR 707.12: a copy of a card that is cast is a cast, with a payment of its own.
    [Theory]
    [InlineData(true, 19)]
    [InlineData(false, 20)]
    public async Task ACastCopyQualifiesByItsOwnPayment(bool treasure, int bob)
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Exile);
        await Tap(game, game.Alice, treasure ? Treasure(game, game.Alice)
            : (Permanent)game.Place(game.Alice, "Mountain"), ManaColor.Red);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        var casts = game.Record<SpellCastEvent>();
        game.PushSpell(game.Alice, game.Game.CreateCard(game.Alice, "Divination"),
            new Effect("cast a copy", async ctx => await CardCopies.MayCastCopyAsync(ctx, ctx.Controller, bolt)));

        await game.ResolveAsync();

        casts.Should().ContainSingle().Which.Spell.Card.Should().NotBeSameAs(bolt);
        Lives(game).Should().Equal(20, bob, bob - 3);
    }

    // CR 106.3: mana made by an ability paid for with Treasure mana is that ability's source's mana.
    [Fact]
    public async Task TreasureManaFilteredThroughAnotherProducerIsNotTreasureMana()
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Black);
        await Tap(game, game.Alice, (Permanent)game.Place(game.Alice, "Boros Signet"), ManaColor.Red);
        game.Alice.ManaPool.Counts.Total.Should().Be(2, "the Treasure's mana paid for the Signet's");

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand), game.Alice))
            .Should().BeTrue();
        await Quiet(game);

        Lives(game).Should().Equal(17, 20, 20);
    }

    // CR 601.2g-h: a Treasure sacrificed as an additional cost makes no mana, so only one that paid counts.
    [Theory]
    [InlineData("Swamp", 20)]
    [InlineData("Treasure Token", 18)]
    public async Task ATreasureSacrificedToTheCostIsNotManaSpent(string payer, int life)
    {
        using var game = new TestGame(alice: new(Deck: ["Island", "Island", "Island"]), carol: new());
        await TalentAtLevelThree(game);
        ClearTreasures(game);
        var kept = Treasure(game, game.Alice);
        await Tap(game, game.Alice, (Permanent)game.Place(game.Alice, "Swamp"), ManaColor.Black);
        await Tap(game, game.Alice, payer == "Treasure Token" ? Treasure(game, game.Alice)
            : (Permanent)game.Place(game.Alice, "Swamp"), ManaColor.Black);

        (await CastDispute(game, kept)).Should().BeTrue();
        kept.Zone.Should().NotBe(ZoneType.Battlefield);
        await game.ResolveAsync();

        Lives(game).Should().Equal(20, life, life);
    }

    // CR 601.2h, 732.1: the only Treasure cannot both make mana and be sacrificed to the additional cost.
    [Fact]
    public async Task ATreasureLostBeforeThePaymentCompletesGivesNoCastAndNoTrigger()
    {
        using var game = new TestGame(alice: new(Deck: ["Island", "Island", "Island"]), carol: new());
        await TalentAtLevelThree(game);
        ClearTreasures(game);
        var only = Treasure(game, game.Alice);
        game.Place(game.Alice, "Swamp");

        (await CastDispute(game, only)).Should().BeFalse();

        only.Zone.Should().Be(ZoneType.Battlefield);
        only.IsTapped.Should().BeFalse();
        await Quiet(game);

        // One more land pays, and the same Treasure is only the sacrifice.
        game.Script(game.Alice).DiscardQueuedAnswers();
        game.Place(game.Alice, "Swamp");
        (await CastDispute(game, only)).Should().BeTrue();
        only.Zone.Should().NotBe(ZoneType.Battlefield);
        await Quiet(game);
        Lives(game).Should().Equal(20, 20, 20);
    }

    // CR 400.7, 603.4: the answer is about one spell object. The same card, countered and cast again in response to
    // the trigger, has a payment of its own and changes nothing about the firing that waits.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardCounteredAndCastAgainHasItsOwnAnswer(bool treasureFirst)
    {
        using var game = new TestGame(alice: new(Deck: ["Island", "Island", "Island"]), carol: new());
        await TalentAtLevelThree(game);
        ClearTreasures(game);
        var twice = game.Place(game.Alice, "Think Twice", ZoneType.Hand);
        await Blue(game, 2, treasureFirst);
        (await game.CastAsync(game.Alice, twice)).Should().BeTrue();
        await PutTriggers(game);
        using (game.Game.EnterScope())
            Fx.Counter(game.Services.Stack, game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single());
        twice.Zone.Should().Be(ZoneType.Graveyard);

        await Blue(game, 3, !treasureFirst);
        var way = CastOptions.Candidates(game.Alice, game.Context()).Single(option => ReferenceEquals(option.Card, twice));
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(twice, [], AlternativeCost: way.Alternative)))
            .Should().BeTrue();
        await PutTriggers(game);
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle();
        await game.ResolveAsync();

        Lives(game).Should().Equal(20, 18, 18);
    }

    // CR 202.3, 708.4: a face-down spell has no mana cost, so its mana value is 0 whatever was paid.
    [Fact]
    public async Task AFaceDownSpellTriggersForZero()
    {
        using var game = new TestGame(carol: new());
        await TalentAtLevelThree(game);
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        card.AddAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{2}")).CreateAbility(card, game.Alice));
        for (var i = 0; i < 3; i++) await Tap(game, game.Alice, Treasure(game, game.Alice), ManaColor.Red);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: FaceDownCastCost.Of(card))))
            .Should().BeTrue();
        await PutTriggers(game);
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle()
            .Which.TriggeringSpellManaValue.Should().Be(0);
        await game.ResolveAsync();

        Lives(game).Should().Equal(20, 20, 20);
    }

    // CR 109.5, 603.3a: "you" is the Class's controller as the spell is cast.
    [Fact]
    public async Task AStolenClassWatchesItsNewControllersCasts()
    {
        using var game = new TestGame(carol: new());
        var talent = await TalentAtLevelThree(game);
        using (game.Game.EnterScope()) talent.ChangeController(game.Bob);

        await CastBears(game);
        await Quiet(game);
        game.SetTurn(game.Bob);
        await Tap(game, game.Bob, Treasure(game, game.Bob), ManaColor.Red);
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Goblin Balloon Brigade", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        Lives(game).Should().Equal(19, 20, 19);
    }

    // CR 400.7, 716.2: a Class that left and came back is a new object at level 1. The firing is the old one's.
    [Fact]
    public async Task AClassThatReturnsKeepsTheWaitingTriggerAndLosesTheLine()
    {
        using var game = new TestGame(carol: new());
        var talent = await TalentAtLevelThree(game);
        await CastBears(game);
        await PutTriggers(game);
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(talent, ZoneType.Battlefield, ZoneType.Exile, game.Alice);
            game.Services.Zones.MoveCard(talent, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }
        talent.ClassState!.CurrentLevel.Should().Be(1);
        await game.ResolveAsync();
        Lives(game).Should().Equal(20, 18, 18);

        await CastBears(game);
        await game.ResolveAsync();
        Lives(game).Should().Equal(20, 18, 18);
    }

    // CR 102.3, 120.4, 616.1: every opponent at a five-seat table, each once, through a damage replacement.
    [Fact]
    public async Task AFiveSeatTableIsDealtOneDamageEach()
    {
        using var game = new TestGame(carol: new(), dave: new(), erin: new());
        await TalentAtLevelThree(game);
        game.Place(game.Bob, "Furnace of Rath");
        var dealt = game.Record<DamageDealtEvent>();

        await CastBears(game);
        await game.ResolveAsync();

        Lives(game).Should().Equal(20, 16, 16, 16, 16);
        dealt.Should().HaveCount(4).And.OnlyContain(e => e.Amount == 4);
    }

    private static async Task<bool> CastDispute(TestGame game, Permanent sacrificed)
    {
        var dispute = game.Place(game.Alice, "Deadly Dispute", ZoneType.Hand);
        game.Script(game.Alice).QueueFromBattlefield(sacrificed);
        return await game.CastAsync(game.Alice, dispute);
    }

    private static async Task Blue(TestGame game, int count, bool treasure)
    {
        for (var i = 0; i < count; i++)
            await Tap(game, game.Alice, treasure ? Treasure(game, game.Alice)
                : (Permanent)game.Place(game.Alice, "Island"), ManaColor.Blue);
    }

    /// <summary>Remove the two tapped Treasures the Class made as it entered.</summary>
    private static void ClearTreasures(TestGame game)
    {
        foreach (var made in game.Alice.Zones.Battlefield.GetCards().Where(card => card.Name == "Treasure Token").ToArray())
            game.Leave(made, ZoneType.Graveyard);
    }
}
