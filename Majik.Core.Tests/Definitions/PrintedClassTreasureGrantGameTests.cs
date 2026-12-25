using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tests.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// CR 605.1a, 611.3a, 613.1f, 717.2a: Alchemist's Talent's level 2 line, and Goldspan Dragon's line of the same
/// words. Each Treasure its controller controls has a second mana ability that makes two mana of one color.
/// </summary>
public sealed class PrintedClassTreasureGrantGameTests
{
    private const string Talent = "Alchemist's Talent";

    [Fact]
    public async Task TheGrantStartsAtLevelTwoBesideThePrintedAbility()
    {
        using var game = new TestGame();
        var talent = await Enter(game, game.Alice);
        var treasure = Treasure(game, game.Alice);

        Doubles(treasure).Should().BeEmpty("the Class is level 1");
        await LevelTwo(game, talent);

        Doubles(treasure).Should().HaveCount(5);
        Singles(treasure).Should().HaveCount(5);
        await Tap(game, game.Alice, treasure, "RR");
        game.Alice.ManaPool.Units.Should().HaveCount(2)
            .And.OnlyContain(unit => unit.Color == ManaColor.Red && unit.Treasure);
        treasure.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("WW", ManaColor.White)]
    [InlineData("UU", ManaColor.Blue)]
    [InlineData("BB", ManaColor.Black)]
    [InlineData("RR", ManaColor.Red)]
    [InlineData("GG", ManaColor.Green)]
    public async Task EachColorIsTwoOfThatColorAndTheTreasureIsSpent(string mana, ManaColor color)
    {
        using var game = new TestGame();
        await LevelTwo(game, await Enter(game, game.Alice));
        var treasure = Treasure(game, game.Alice);

        await Tap(game, game.Alice, treasure, mana);

        game.Services.Stack.GetAll().Should().BeEmpty("a mana ability uses no stack (CR 605.3b)");
        game.Alice.ManaPool.Units.Select(unit => unit.Color).Should().Equal(color, color);
        treasure.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ANontokenTreasureGainsItAndKeepsItsOwnAbility()
    {
        using var game = new TestGame();
        await LevelTwo(game, await Enter(game, game.Alice));
        var stockpile = (Permanent)game.Place(game.Alice, "Glittering Stockpile");
        var printed = stockpile.Abilities.OfType<IManaAbility>().Where(a => a.ManaGenerated.TotalValue == 1).ToArray();

        Doubles(stockpile).Should().HaveCount(5);
        printed.Should().NotBeEmpty();
        await Tap(game, game.Alice, stockpile, "GG");

        game.Alice.ManaPool.Units.Select(unit => unit.Color).Should().Equal(ManaColor.Green, ManaColor.Green);
        stockpile.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task OnlyTreasuresYouControlHaveItAsControlChanges()
    {
        using var game = new TestGame(carol: new());
        var talent = await Enter(game, game.Alice);
        await LevelTwo(game, talent);
        var mine = Treasure(game, game.Alice);
        var theirs = Treasure(game, game.Bob);
        var mountain = (Permanent)game.Place(game.Alice, "Mountain");

        Doubles(theirs).Should().BeEmpty();
        Doubles(mountain).Should().BeEmpty("it is no Treasure");
        mine.ChangeController(game.Bob);
        Doubles(mine).Should().BeEmpty();
        theirs.ChangeController(game.Alice);
        Doubles(theirs).Should().HaveCount(5);
        talent.ChangeController(game.Carol);
        Doubles(theirs).Should().BeEmpty();
        Doubles(Treasure(game, game.Carol)).Should().HaveCount(5);
    }

    [Fact]
    public async Task APermanentThatBecomesATreasureHasItWhileItIsOne()
    {
        using var game = new TestGame();
        await LevelTwo(game, await Enter(game, game.Alice));
        var maker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var mountain = (Permanent)game.Place(game.Alice, "Mountain");

        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Land)),
                new LayerPart.Type(TypeChange.Add(types: [CardType.Artifact], subtypes: [CardSubtype.Treasure]))),
            Layer.Type, maker));
        Doubles(mountain).Should().HaveCount(5);
        await Tap(game, game.Alice, mountain, "UU");
        game.Alice.ManaPool.Units.Should().HaveCount(2).And.OnlyContain(unit => unit.Treasure);
        mountain.Zone.Should().Be(ZoneType.Graveyard);

        var second = (Permanent)game.Enter(game.Alice, "Mountain");
        Doubles(second).Should().HaveCount(5);
        game.Leave(maker, ZoneType.Graveyard);
        Doubles(second).Should().BeEmpty();
    }

    [Fact]
    public async Task ASummoningSickTreasureCreatureCannotTapForIt()
    {
        using var game = new TestGame();
        await LevelTwo(game, await Enter(game, game.Alice));
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bears.HasSummoningSickness = true;
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
                new LayerPart.Type(TypeChange.Add(types: [CardType.Artifact], subtypes: [CardSubtype.Treasure]))),
            Layer.Type, bears));
        var ability = Doubles(bears).First();

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(bears, ability))).Should().BeFalse();
        bears.ClearSummoningSickness();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(bears, ability))).Should().BeTrue();
    }

    [Theory]
    [InlineData(CardType.Enchantment)]
    [InlineData(CardType.Artifact)]
    public async Task LosingAllAbilitiesAfterTheClassTakesItAway(CardType losers)
    {
        using var game = new TestGame();
        await LevelTwo(game, await Enter(game, game.Alice));
        var treasure = Treasure(game, game.Alice);
        var remover = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        var effect = new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(losers)),
                new LayerPart.Abilities(new AbilityChange.RemoveAllAbilities())),
            Layer.Abilities, remover);
        game.Services.Effects.Register(effect);

        Doubles(treasure).Should().BeEmpty();
        game.Services.Effects.Unregister(effect);
        Doubles(treasure).Should().HaveCount(5);
    }

    [Fact]
    public async Task TwoTalentsGrantTwoAbilitiesNeverFourMana()
    {
        using var game = new TestGame();
        await LevelTwo(game, await Enter(game, game.Alice));
        await LevelTwo(game, await Enter(game, game.Alice));
        var treasure = Treasure(game, game.Alice);

        Doubles(treasure).Should().HaveCount(10);
        await Tap(game, game.Alice, treasure, "BB");

        game.Alice.ManaPool.Units.Should().HaveCount(2);
    }

    [Fact]
    public async Task TheClassLeavingEndsTheGrantAndFloatingManaStays()
    {
        using var game = new TestGame();
        var talent = await Enter(game, game.Alice);
        await LevelTwo(game, talent);
        var first = Treasure(game, game.Alice);
        var second = Treasure(game, game.Alice);
        await Tap(game, game.Alice, first, "WW");
        var stale = Doubles(second).First();

        game.Leave(talent, ZoneType.Graveyard);

        Doubles(second).Should().BeEmpty();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(second, stale))).Should().BeFalse();
        second.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.ManaPool.Units.Should().HaveCount(2);
    }

    [Fact]
    public async Task ANewCopyOfTheClassStartsWithoutItAndALeveledPermanentKeepsIt()
    {
        using var game = new TestGame();
        var talent = await Enter(game, game.Alice);
        await LevelTwo(game, talent);
        var treasure = Treasure(game, game.Alice);

        var copy = TokenFactory.CreateCopies(talent, game.Alice, 1, game.Services.Zones).Single();
        await game.ResolveAsync();
        Doubles(treasure).Should().HaveCount(5, "the copy is level 1");
        game.Leave(talent, ZoneType.Exile);
        Doubles(treasure).Should().BeEmpty();

        await LevelTwo(game, (Permanent)copy);
        Doubles(treasure).Should().HaveCount(5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoldspanGrantsItsOwnBesideThePrintedAbility(bool withTalent)
    {
        using var game = new TestGame();
        if (withTalent) await LevelTwo(game, await Enter(game, game.Alice));
        var dragon = game.Place(game.Alice, "Goldspan Dragon");
        var treasure = Treasure(game, game.Alice);

        Singles(treasure).Should().HaveCount(5, "Treasures keep their printed ability");
        Doubles(treasure).Should().HaveCount(withTalent ? 10 : 5);
        Doubles(Treasure(game, game.Bob)).Should().BeEmpty();
        await Tap(game, game.Alice, treasure, "R");
        game.Alice.ManaPool.Units.Should().ContainSingle();
        game.Leave(dragon, ZoneType.Graveyard);
        Doubles(Treasure(game, game.Alice)).Should().HaveCount(withTalent ? 5 : 0);
    }

    // CR 106.3, 603.4: mana from the granted ability is mana from a Treasure, so level 3 sees it.
    [Fact]
    public async Task ManaFromTheGrantedAbilityIsTreasureManaForLevelThree()
    {
        using var game = new TestGame();
        var talent = await Enter(game, game.Alice);
        await LevelTwo(game, talent);
        game.AddMana(game.Alice, "4R");
        var bar = talent.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Label == "{4}{R}: Level 3");
        (await game.ActivateAsync(game.Alice, bar)).Should().BeTrue();
        await game.ResolveAsync();

        await Tap(game, game.Alice, Treasure(game, game.Alice), "GG");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
    }

    // CR 613.7: an effect that removes abilities takes the grant only when its timestamp is the later one.
    [Fact]
    public async Task AnEarlierRemovalOfATreasuresAbilitiesDoesNotTakeTheLaterGrant()
    {
        using var game = new TestGame();
        var remover = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardSubtype.Treasure)),
                new LayerPart.Abilities(new AbilityChange.RemoveAllAbilities())),
            Layer.Abilities, remover));
        await LevelTwo(game, await Enter(game, game.Alice));
        var treasure = Treasure(game, game.Alice);

        Singles(treasure).Should().BeEmpty();
        Doubles(treasure).Should().HaveCount(5);
    }

    // CR 601.2g, 605.3a: the Tower takes the only source of the grant, so the Treasure has to be used first.
    [Fact]
    public async Task APaymentUsesTheGrantBeforeItSacrificesTheSource()
    {
        using var game = new TestGame();
        var dragon = game.Place(game.Alice, "Goldspan Dragon");
        var tower = game.Place(game.Alice, "Phyrexian Tower");
        var treasure = Treasure(game, game.Alice);
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var request = TestPayments.Request(game.Alice, "4", giant);

        var plan = request.PlanFrom([tower, treasure]);

        plan.Should().NotBeNull();
        plan!.Activations.Select(step => step.Source).Should().Equal(treasure.Ref, ((Card)tower).Ref);
        var reversed = request.PlanWith(plan.Activations.Reverse().ToArray());
        request.Check(PaymentAnswer.Of(reversed)).Should().NotBeNull("the grant ends with the Dragon");
        (await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid.Should().BeTrue();
        dragon.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 613.1f, 613.8a: whether the grant exists depends on the effect that removes the Dragon's abilities, so the
    // removal applies first whichever of the two is older.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AGoldspanThatLosesItsAbilitiesGrantsNothing(bool removerFirst, bool copy)
    {
        using var game = new TestGame();
        var remover = removerFirst ? game.Enter(game.Bob, "Dress Down") : null;
        var dragon = (Permanent)game.Enter(game.Alice, "Goldspan Dragon");
        if (copy)
        {
            var token = TokenFactory.CreateCopies(dragon, game.Alice, 1, game.Services.Zones).Single();
            game.Leave(dragon, ZoneType.Exile);
            dragon = token;
        }
        var treasure = Treasure(game, game.Alice);
        if (remover is null) Doubles(treasure).Should().HaveCount(5);

        remover ??= game.Enter(game.Bob, "Dress Down");
        Doubles(treasure).Should().BeEmpty();
        Singles(treasure).Should().HaveCount(5);
        game.Leave(remover, ZoneType.Graveyard);

        Doubles(treasure).Should().HaveCount(5);
        dragon.ChangeController(game.Bob);
        Doubles(treasure).Should().BeEmpty();
        Doubles(Treasure(game, game.Bob)).Should().HaveCount(5);
    }

    // CR 601.2g: a bot's payment sacrifices as few Treasures as it can, and makes two mana only where one would not do.
    [Theory]
    [InlineData(0, 1, "1", 1, 0)]
    [InlineData(0, 3, "2", 1, 0)]
    [InlineData(0, 3, "3", 2, 0)]
    [InlineData(0, 3, "4", 2, 0)]
    [InlineData(0, 3, "RG", 2, 0)]
    [InlineData(0, 3, "RR", 1, 0)]
    [InlineData(1, 3, "2", 1, 0)]
    [InlineData(1, 3, "3", 1, 0)]
    [InlineData(2, 3, "2", 0, 0)]
    [InlineData(2, 3, "4", 1, 0)]
    [InlineData(2, 3, "2RR", 1, 0)]
    [InlineData(2, 3, "2RG", 1, 0)]
    public async Task ABotsPaymentSacrificesTheFewestTreasures(int lands, int treasures, string cost, int spent, int left)
    {
        foreach (var grantor in new[] { "Goldspan Dragon", Talent })
        {
            using var game = new TestGame();
            if (grantor == Talent) await LevelTwo(game, await Enter(game, game.Alice));
            else game.Place(game.Alice, grantor);
            for (var i = 0; i < lands; i++) game.Place(game.Alice, "Forest");
            var tokens = Enumerable.Range(0, treasures).Select(_ => Treasure(game, game.Alice)).ToArray();
            var request = TestPayments.Request(game.Alice, cost);

            var sources = request.Context.Search.SelectSourcesAllowing(game.Alice, request.Mana, BotManaPolicy.MadeToBeSpent);
            sources.Should().NotBeNull();
            var plan = request.PlanFrom(sources!);
            (await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid.Should().BeTrue();
            game.Alice.ManaPool.Total.Should().Be(left, "{0} pays {1}", grantor, cost);

            tokens.Count(token => token.Zone != ZoneType.Battlefield).Should().Be(spent, "{0} pays {1}", grantor, cost);
        }
    }

    // CR 613: the grant of a copied game is that game's own, for a definition and for a factory card.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheGameHoldsItsOwnGrant(bool goldspan)
    {
        using var game = new TestGame();
        Permanent source;
        if (goldspan) source = (Permanent)game.Enter(game.Alice, "Goldspan Dragon");
        else await LevelTwo(game, source = await Enter(game, game.Alice));
        var treasure = Treasure(game, game.Alice);

        using var copy = new GameCopy(game);
        Doubles(copy.Of(treasure)).Should().HaveCount(5);
        using (var nested = copy.Fork())
        {
            nested.Of(copy.Of(source)).ChangeController(nested.Of(copy.Of(game.Bob)));
            Doubles(nested.Of(copy.Of(treasure))).Should().BeEmpty();
        }
        Doubles(copy.Of(treasure)).Should().HaveCount(5);
        copy.Of(source).ChangeController(copy.Of(game.Bob));
        Doubles(copy.Of(treasure)).Should().BeEmpty();
        Doubles(treasure).Should().HaveCount(5);
    }

    private static async Task<Permanent> Enter(TestGame game, Player player)
    {
        var talent = await game.EnterAsync(player, (Permanent)DefinitionBuild.Build(
            EmbeddedCardRepository.Shared.GetByName(Talent)!.Print, player));
        await game.ResolveAsync();
        // The entry's own tapped Treasures would confuse the counts.
        foreach (var token in player.Zones.Battlefield.GetCards().OfType<Permanent>()
                     .Where(card => card.IsToken && card.Name == "Treasure").ToArray())
            game.Leave(token, ZoneType.Graveyard);
        return talent;
    }

    private static async Task LevelTwo(TestGame game, Permanent talent)
    {
        var controller = talent.Controller!;
        game.SetTurn(controller);
        game.AddMana(controller, "1R");
        var bar = talent.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Label == "{1}{R}: Level 2");
        (await game.ActivateAsync(controller, bar)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static Permanent Treasure(TestGame game, Player player) =>
        (Permanent)TokenFactory.CreateTreasure(player, game.Services.Zones);

    private static IManaAbility[] Doubles(Permanent card) =>
        card.Abilities.OfType<IManaAbility>().Where(ability => ability.ManaGenerated.TotalValue == 2).ToArray();

    private static IManaAbility[] Singles(Permanent card) =>
        card.Abilities.OfType<IManaAbility>().Where(ability => ability.ManaGenerated.TotalValue == 1).ToArray();

    private static async Task Tap(TestGame game, Player player, Permanent card, string mana)
    {
        var wanted = ManaCost.Parse(mana);
        var ability = card.Abilities.OfType<IManaAbility>().First(a => a.ManaGenerated.Equals(wanted));
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(card, ability))).Should().BeTrue();
    }
}
