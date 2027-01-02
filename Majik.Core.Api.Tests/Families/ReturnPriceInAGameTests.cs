using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Players.Agents;
using Majik.Core.Keywords;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[WholeCards.OwnCardRows("Exercises the printed return prices and the players named by each instruction.")]
public sealed partial class ReturnPriceInAGameTests
{
    [Theory]
    [InlineData(2, false, true)]
    [InlineData(2, true, true)]
    [InlineData(4, false, true)]
    [InlineData(4, false, false)]
    public async Task KarooRequiresAnUntappedPlainsAndAllowsDeclining(int seats, bool tapped, bool pay)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var you = game.Alice;
        var plains = (Permanent)game.Place(you, "Plains");
        game.Place(you, "Island");
        if (tapped) Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(plains, Assert.Single(plains.Abilities.OfType<IManaAbility>()))));
        var karoo = (Permanent)game.Place(you, "Karoo", ZoneType.Hand);
        game.Script(you).QueueYesNo(pay);

        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(karoo)));
        await game.ResolveAsync();

        var paid = !tapped && pay;
        Assert.Equal(paid ? ZoneType.Battlefield : ZoneType.Graveyard, karoo.Zone);
        Assert.Equal(paid ? ZoneType.Hand : ZoneType.Battlefield, plains.Zone);
    }

    public static IEnumerable<object[]> Lands()
    {
        foreach (var seats in new[] { 2, 4 })
        {
            yield return ["Coral Atoll", seats, "Island", "{C}{U}", true];
            yield return ["Dormant Volcano", seats, "Mountain", "{C}{R}", true];
            yield return ["Everglades", seats, "Swamp", "{C}{B}", true];
            yield return ["Jungle Basin", seats, "Forest", "{C}{G}", true];
            yield return ["Karoo", seats, "Plains", "{C}{W}", true];
            yield return ["Crosis's Catacombs", seats, "Island", "{U}{B}{R}", false];
            yield return ["Darigaaz's Caldera", seats, "Swamp", "{B}{R}{G}", false];
            yield return ["Dromar's Cavern", seats, "Plains", "{W}{U}{B}", false];
            yield return ["Rith's Grove", seats, "Mountain", "{R}{G}{W}", false];
            yield return ["Treva's Ruins", seats, "Forest", "{G}{W}{U}", false];
        }
    }

    [ReleaseCardTheory]
    [MemberData(nameof(Lands))]
    [Validates("Coral Atoll", 2), Validates("Dormant Volcano", 2), Validates("Everglades", 2)]
    [Validates("Jungle Basin", 2), Validates("Karoo", 2), Validates("Crosis's Catacombs", 1)]
    [Validates("Darigaaz's Caldera", 1), Validates("Dromar's Cavern", 1), Validates("Rith's Grove", 1), Validates("Treva's Ruins", 1)]
    public async Task TheLandReturnsThePrintedKindAndHasItsPrintedMana(
        string name, int seats, string land, string mana, bool entersTapped)
    {
        using var game = AtSeats(seats);
        var you = game.Alice;
        var eligible = (Permanent)game.Place(you, land);
        if (!entersTapped)
            Assert.True(await game.ActAsync(you,
                new PriorityAction.ActivateManaAbility(eligible, Assert.Single(eligible.Abilities.OfType<IManaAbility>()))));
        game.Place(you, "Grizzly Bears");
        var entered = (Permanent)game.Place(you, name, ZoneType.Hand);
        game.Script(you).QueueYesNo(true);

        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(entered)));
        Assert.Equal(entersTapped, entered.IsTapped);
        var abilities = entered.Abilities.OfType<IManaAbility>().ToArray();
        if (!entersTapped)
        {
            Assert.Equal(3, abilities.Length);
            Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(entered, abilities[0])));
        }
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, eligible.Zone);
        Assert.Equal(ZoneType.Battlefield, entered.Zone);
        Assert.True(entered.IsTapped);
        if (entersTapped) Assert.Equal(ManaCost.Parse(mana), Assert.Single(abilities).ManaGenerated);
        else
        {
            Assert.Equal(3, abilities.Length);
            Assert.All(mana.Where(char.IsLetter), symbol =>
                Assert.Contains(abilities, ability => ability.ManaGenerated == ManaCost.Parse($"{{{symbol}}}")));
        }
    }

    public static IEnumerable<object[]> Entries()
    {
        foreach (var seats in new[] { 2, 4 })
        {
            yield return ["Bull Elephant", seats, "CCCG", "Forest", 2, false];
            yield return ["Faerie Impostor", seats, "U", "Grizzly Bears", 1, false];
            yield return ["Quickling", seats, "CU", "Grizzly Bears", 1, false];
            yield return ["Glint Hawk", seats, "W", "Mind Stone", 1, false];
            yield return ["Drake Familiar", seats, "CU", "Glorious Anthem", 1, true];
        }
    }

    [ReleaseCardTheory]
    [MemberData(nameof(Entries))]
    [Validates("Bull Elephant", 1), Validates("Faerie Impostor", 2), Validates("Quickling", 3)]
    [Validates("Glint Hawk", 2), Validates("Drake Familiar", 2)]
    public async Task EntryPaysWithTheCompleteLivePrice(string name, int seats, string mana,
        string fodder, int count, bool opposing)
    {
        using var game = AtSeats(seats);
        var payer = game.Alice;
        var owner = opposing ? game.Bob : payer;
        var returned = Enumerable.Range(0, count).Select(_ => game.Place(owner, fodder)).ToArray();
        var source = game.Place(payer, name, ZoneType.Hand);
        game.AddMana(payer, mana);
        game.Script(payer).QueueYesNo(true);

        Assert.True(await game.CastAsync(payer, source));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.All(returned, card => Assert.Contains(card, owner.Zones.Hand.GetCards()));
    }

    [ReleaseCardTheory]
    [InlineData("Living Tsunami", 2, "Forest")]
    [InlineData("Living Tsunami", 4, "Forest")]
    [InlineData("Waterspout Djinn", 2, "Island")]
    [InlineData("Waterspout Djinn", 4, "Island")]
    [Validates("Living Tsunami", 2), Validates("Waterspout Djinn", 2)]
    public async Task TwoUpkeepPaymentsCannotUseTheSameLand(string name, int seats, string land)
    {
        using var game = AtSeats(seats);
        var player = game.Alice;
        var first = game.Place(player, name);
        var second = game.Place(player, name);
        var returned = game.Place(player, land);
        game.Script(player).QueueYesNo(true);
        game.SetTurn(player);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Hand, returned.Zone);
        Assert.Contains(ZoneType.Graveyard, new[] { first.Zone, second.Zone });
        Assert.Contains(ZoneType.Battlefield, new[] { first.Zone, second.Zone });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Curfew", 1)]
    public async Task CurfewGathersEveryPlayersChoiceBeforeMovingToOwners(int seats)
    {
        using var game = AtSeats(seats);
        var alice = game.Alice;
        var bob = game.Bob;
        var creatures = game.Players.Select(p => (Permanent)game.Place(p, "Grizzly Bears")).ToArray();
        using (game.Game.EnterScope())
        {
            creatures[0].ChangeController(bob);
            creatures[1].ChangeController(alice);
        }
        var chosen = new[] { creatures[1], creatures[0] }.Concat(creatures.Skip(2)).ToArray();
        var order = new List<Permanent>();
        for (var seat = 0; seat < seats; seat++)
        {
            var player = game.Players[seat];
            game.Place(player, "Hill Giant");
            var creature = chosen[seat];
            game.Script(player).QueueChoice(options =>
            {
                Assert.All(creatures, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
                order.Add(creature);
                return [Assert.Single(options, option => ReferenceEquals(option, creature))];
            });
        }
        var curfew = game.Place(alice, "Curfew", ZoneType.Hand);
        game.AddMana(alice, "U");

        Assert.True(await game.CastAsync(alice, curfew));
        await game.ResolveAsync();

        Assert.Equal(chosen, order);
        Assert.All(creatures, card => Assert.Contains(card, card.Owner!.Zones.Hand.GetCards()));
    }

    [ReleaseCardTheory]
    [InlineData("Sunken Hope", 2)]
    [InlineData("Sunken Hope", 4)]
    [InlineData("Blood Clock", 2)]
    [InlineData("Blood Clock", 4)]
    [InlineData("Umbilicus", 2)]
    [InlineData("Umbilicus", 4)]
    [Validates("Sunken Hope", 1), Validates("Blood Clock", 1), Validates("Umbilicus", 1)]
    public async Task TheUpkeepPlayerMakesTheChoice(string name, int seats)
    {
        using var game = AtSeats(seats);
        game.Place(game.Alice, name);
        var returned = game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Hill Giant");
        game.Script(game.Bob).QueueYesNo(false);
        game.Script(game.Bob).QueueChoice(options => [Assert.Single(options, option => ReferenceEquals(option, returned))]);
        game.SetTurn(game.Bob);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Contains(returned, game.Bob.Zones.Hand.GetCards());
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Mana Breach", 1)]
    public async Task ManaBreachAsksTheCaster(int seats)
    {
        using var game = AtSeats(seats);
        game.Place(game.Alice, "Mana Breach");
        var bob = game.Bob;
        var land = game.Place(bob, "Forest");
        game.Place(game.Alice, "Island");
        game.SetTurn(bob);
        game.AddMana(bob, "CG");
        var bears = game.Place(bob, "Grizzly Bears", ZoneType.Hand);

        Assert.True(await game.CastAsync(bob, bears));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.Contains(land, bob.Zones.Hand.GetCards());
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
    }

    [ReleaseCardTheory]
    [InlineData("Karoo", true)]
    [InlineData("Karoo", false)]
    public async Task APlainsTappedAfterKarooEntersCannotPay(string name, bool tapInResponse)
    {
        using var game = AtSeats(2);
        var player = game.Alice;
        var plains = (Permanent)game.Place(player, "Plains");
        var karoo = game.Place(player, name, ZoneType.Hand);
        game.Script(player).QueueYesNo(true);

        Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(karoo)));
        if (tapInResponse)
            Assert.True(await game.ActAsync(player,
                new PriorityAction.ActivateManaAbility(plains, Assert.Single(plains.Abilities.OfType<IManaAbility>()))));
        await game.ResolveAsync();

        Assert.Equal(tapInResponse ? ZoneType.Graveyard : ZoneType.Battlefield, karoo.Zone);
        Assert.Equal(tapInResponse ? ZoneType.Battlefield : ZoneType.Hand, plains.Zone);
    }

    [ReleaseCardTheory]
    [InlineData("Bull Elephant", "CCCG", "Forest")]
    [InlineData("Quickling", "CU", null)]
    [InlineData("Glint Hawk", "W", null)]
    public async Task ItCannotPayWithAShortPrice(string name, string mana, string? partial)
    {
        using var game = AtSeats(2);
        var player = game.Alice;
        var kept = partial is null ? null : game.Place(player, partial);
        var source = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        game.Script(player).QueueYesNo(true);

        Assert.True(await game.CastAsync(player, source));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        if (kept is not null) Assert.Equal(ZoneType.Battlefield, kept.Zone);
    }

    [Fact]
    public async Task DrakeFamiliarReturnsAnOpposingEnchantmentWithShroud()
    {
        using var game = AtSeats(2);
        var you = game.Alice;
        var foe = game.Bob;
        var anthem = game.Place(foe, "Glorious Anthem");
        var grove = game.Place(foe, "Sterling Grove");
        var drake = game.Place(you, "Drake Familiar", ZoneType.Hand);
        game.AddMana(you, "CU");
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueChoice(options => [Assert.Single(options, card => ReferenceEquals(card, anthem))]);

        Assert.True(await game.CastAsync(you, drake));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, drake.Zone);
        Assert.Equal(ZoneType.Battlefield, grove.Zone);
        Assert.Contains(anthem, foe.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2, true, false)]
    [InlineData(4, true, true)]
    [InlineData(2, false, false)]
    [Validates("Geothermal Kami", 1)]
    public async Task KamiGainsLifeOnlyWhenTheFullPriceIsPaid(int seats, bool pay, bool replaced)
    {
        using var game = AtSeats(seats);
        var player = game.Alice;
        var enchantment = game.Place(player, "Glorious Anthem");
        var opponentEnchantment = game.Place(game.Bob, "Glorious Anthem");
        var kami = game.Place(player, "Geothermal Kami", ZoneType.Hand);
        game.AddMana(player, "CCCG");
        game.Script(player).QueueYesNo(pay);
        if (replaced)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card.Name == enchantment.Name && move.ToZone == ZoneType.Hand,
                (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));

        Assert.True(await game.CastAsync(player, kami));
        await game.ResolveAsync();

        Assert.Equal(pay ? 23 : 20, player.LifeTotal);
        Assert.Equal(!pay ? ZoneType.Battlefield : replaced ? ZoneType.Exile : ZoneType.Hand, enchantment.Zone);
        Assert.Equal(ZoneType.Battlefield, opponentEnchantment.Zone);

        if (!replaced || !pay) return;
        var nextEnchantment = game.Place(player, "Glorious Anthem");
        var nextKami = game.Place(player, "Geothermal Kami", ZoneType.Hand);
        game.AddMana(player, "CCCG");
        game.Script(player).QueueYesNo(true);

        Assert.True(await game.CastAsync(player, nextKami));
        await game.ResolveAsync();

        Assert.Equal(26, player.LifeTotal);
        Assert.Equal(ZoneType.Hand, nextEnchantment.Zone);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [Validates("Temur Sabertooth", 1)]
    public async Task TheSabertoothMayReturnAnotherCreatureToGainIndestructible(int seats, bool pay)
    {
        using var game = AtSeats(seats);
        var player = game.Alice;
        var source = (Permanent)game.Place(player, "Temur Sabertooth");
        var other = game.Place(player, "Grizzly Bears");
        game.AddMana(player, "CG");
        game.Script(player).QueueYesNo(pay);
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());

        Assert.True(await game.ActAsync(player, new PriorityAction.ActivateAbility(ability, [])));
        Assert.Equal(ZoneType.Battlefield, other.Zone);
        Assert.False(CombatAbilities.HasIndestructible(source));
        await game.ResolveAsync();

        Assert.Equal(pay, CombatAbilities.HasIndestructible(source));
        Assert.Equal(pay ? ZoneType.Hand : ZoneType.Battlefield, other.Zone);
        if (!pay) return;

        var next = game.Place(player, "Hill Giant");
        game.AddMana(player, "CG");
        game.Script(player).QueueYesNo(true);
        Assert.True(await game.ActAsync(player, new PriorityAction.ActivateAbility(ability, [])));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, next.Zone);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [Validates("Biblioplex Kraken", 1), Validates("Biblioplex Kraken", 2)]
    public async Task TheKrakenScriesAndMayReturnAnotherCreatureWhenItAttacks(int seats, bool pay)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(alice: new(Deck: ["Plains", "Island", "Forest", "Mountain"]),
            carol: extra, dave: extra);
        var player = game.Alice;
        var source = (Permanent)game.Place(player, "Biblioplex Kraken", ZoneType.Hand);
        var ally = game.Place(player, "Grizzly Bears");
        var library = player.Zones.Library.GetCards().ToArray();
        game.AddMana(player, "CCCCU");
        game.Script(player).QueueScryDecision(new ScryAction.ScryDecision([library[0]], [library[1], library[2]]));

        Assert.True(await game.CastAsync(player, source));
        await game.ResolveAsync();
        Assert.Equal(library.Skip(1).Append(library[0]), player.Zones.Library.GetCards());

        source.ClearSummoningSickness();
        var foe = game.Bob;
        game.Script(player).QueueYesNo(pay);
        game.Script(player).QueueAttackers(new CombatPlan([new(source, foe)]));
        game.Script(player).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Equal(pay, game.Services.Effects.HasRestriction(source, CombatRestriction.CannotBeBlocked));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(player);

        Assert.Equal(pay ? ZoneType.Hand : ZoneType.Battlefield, ally.Zone);
    }

    [ReleaseCardTheory]
    [InlineData("Blood Clock", 1, false)]
    [InlineData("Blood Clock", 20, true)]
    [InlineData("Umbilicus", 1, false)]
    [InlineData("Umbilicus", 20, true)]
    public async Task TheUpkeepPlayerCanPayWithoutControllingPermanents(string name, int life, bool paid)
    {
        using var game = new TestGame(bob: new(Life: life));
        game.Script(game.Alice).QueueYesNo(true);
        game.Place(game.Alice, name);
        var bob = game.Bob;
        game.Script(bob).QueueYesNo(true);
        game.SetTurn(bob);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(paid ? life - 2 : life, bob.LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task KarooCanBePaidForAfterItLeaves()
    {
        using var game = AtSeats(2);
        var player = game.Alice;
        var plains = game.Place(player, "Plains");
        var karoo = game.Place(player, "Karoo", ZoneType.Hand);
        game.Script(player).QueueYesNo(true);

        Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(karoo)));
        game.Leave(karoo, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, karoo.Zone);
        Assert.Equal(ZoneType.Hand, plains.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheUnpaidTriggerCannotSacrificeAStolenOrReturnedSource(bool blink)
    {
        using var game = AtSeats(2);
        var player = game.Alice;
        var karoo = (Permanent)game.Place(player, "Karoo", ZoneType.Hand);
        Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(karoo)));
        if (blink)
        {
            game.Leave(karoo, ZoneType.Exile);
            game.Place(player, "Plains");
            game.Script(player).QueueYesNo(true);
            game.MoveOntoBattlefield(player, karoo);
        }
        else
        {
            using (game.Game.EnterScope()) karoo.ChangeController(game.Bob);
        }

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, karoo.Zone);
    }

    [Theory]
    [InlineData(false, ZoneType.Command, false)]
    [InlineData(true, ZoneType.Exile, false)]
    [InlineData(false, ZoneType.Command, true)]
    [InlineData(true, ZoneType.Exile, true)]
    public async Task ACommandersReplacementCanRedirectThePriceAndItStillPays(bool exileFirst, ZoneType destination, bool reward)
    {
        var ally = new TestSeat(Deck: ["Plains", "Plains"], Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(alice: ally, bob: ally, carol: ally, dave: ally, format: GameFormat.Commander);
        var source = (Permanent)(reward ? game.Place(game.Alice, "Temur Sabertooth")
            : game.Place(game.Alice, "Quickling", ZoneType.Hand));
        var commander = (Permanent)game.CommandersOf(game.Bob)[0];
        game.Place(game.Bob, commander);
        using (game.Game.EnterScope()) commander.ChangeController(game.Alice);
        if (exileFirst)
        {
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == commander && move.ToZone == ZoneType.Hand,
                (move, _) => move with { ToZone = ZoneType.Exile }));
            game.Script(game.Bob).QueueReplacementOrder(1);
            game.Script(game.Bob).QueueYesNo(false); // Decline the hand replacement if it is offered first.
        }
        game.Script(game.Bob).QueueYesNo(!exileFirst);
        game.Script(game.Alice).QueueYesNo(true);
        game.AddMana(game.Alice, reward ? "CG" : "CU");

        if (reward)
            Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(
                Assert.Single(source.Abilities.OfType<IActivatedAbility>()), [])));
        else Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(destination, commander.Zone);
        if (reward) Assert.True(CombatAbilities.HasIndestructible(source));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void MatchingAPriceReadsTheBattlefieldInOnePass(int lands)
    {
        using var game = new TestGame();
        for (var i = 0; i < lands; i++) game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Forest");
        var reads = 0;
        var cost = new ReturnPermanentYouControlCost("two Forests", _ =>
        {
            reads++;
            return true;
        }, 2, youControl: true, resolving: true);

        Assert.Equal(lands >= 2, cost.CanPay(game.Alice));
        Assert.Equal(Math.Min(2, lands), reads);
        reads = 0;
        Assert.Equal(lands, cost.EligibleCards(game.Alice).Count);
        Assert.Equal(lands, reads);
    }

    [Fact]
    public async Task BothForestsHaveLeftWhenTheFirstReturnIsAnnounced()
    {
        using var game = AtSeats(4);
        var player = game.Alice;
        var first = (Permanent)game.Place(player, "Forest");
        var second = (Permanent)game.Place(game.Bob, "Forest");
        using (game.Game.EnterScope()) second.ChangeController(player);
        var elephant = game.Place(player, "Bull Elephant", ZoneType.Hand);
        game.AddMana(player, "CCCG");
        game.Script(player).QueueYesNo(true);
        var seen = new List<int>();
        game.Services.EventBus.Subscribe<Majik.Core.Events.CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Hand && (move.Card == first || move.Card == second))
                seen.Add(new[] { first, second }.Count(card => card.Zone == ZoneType.Hand));
        });

        Assert.True(await game.CastAsync(player, elephant));
        await game.ResolveAsync();

        Assert.Equal([2, 2], seen);
        Assert.Contains(second, game.Bob.Zones.Hand.CardsView);
        Assert.Equal(ZoneType.Battlefield, elephant.Zone);
    }

    [Fact]
    public async Task ALairMayMakeManaEvenWhenItMustBeSacrificed()
    {
        using var game = AtSeats(2);
        var player = game.Alice;
        game.Place(player, "Treva's Ruins");
        var land = (Permanent)game.Place(player, "Crosis's Catacombs", ZoneType.Hand);
        Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(land)));
        Assert.True(await game.ActAsync(player, new PriorityAction.ActivateManaAbility(land, land.Abilities.OfType<IManaAbility>().First())));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(1, player.ManaPool.Total);
        Assert.Empty(player.Zones.Hand.CardsView);
    }

    [Fact]
    public async Task AnUntappedSourceThatBecameAPlainsCanReturnItself()
    {
        using var game = AtSeats(4);
        var player = game.Alice;
        var land = (Permanent)game.Place(player, "Karoo", ZoneType.Hand);
        Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(land)));
        game.Services.Effects.Register(TypeEffects.AddSubtype(land, CardSubtype.Plains, untilEndOfTurn: true));
        land.Untap();
        game.Script(player).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, land.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewIslandMustStillBePresentAndUntapped(bool phased)
    {
        using var game = AtSeats(2);
        var player = game.Alice;
        var land = (Permanent)game.Place(player, "Forest");
        var source = game.Place(player, "Coral Atoll", ZoneType.Hand);
        Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(source)));
        game.Services.Effects.Register(TypeEffects.AddSubtype(land, CardSubtype.Island, untilEndOfTurn: true));
        if (phased) land.SetPhasedStatus(new(player.Id));
        else land.Tap();
        game.Script(player).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
    }

    [Fact]
    public async Task AReturnedQuicklingIsAnotherCreatureForTheFirstTrigger()
    {
        using var game = AtSeats(4);
        var player = game.Alice;
        var other = game.Place(player, "Grizzly Bears");
        var source = game.Place(player, "Quickling", ZoneType.Hand);
        game.MoveOntoBattlefield(player, source);
        game.Leave(source, ZoneType.Exile);
        game.MoveOntoBattlefield(player, source);
        game.Script(player).QueueYesNo(true);
        game.Script(player).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, other.Zone);
        Assert.Equal(ZoneType.Hand, source.Zone);
    }

    [Fact]
    public async Task AnActivatedRewardCannotFollowABlinkedSource()
    {
        using var game = AtSeats(4);
        var player = game.Alice;
        var source = (Permanent)game.Place(player, "Temur Sabertooth");
        var ally = game.Place(player, "Grizzly Bears");
        game.AddMana(player, "CG");
        game.Script(player).QueueYesNo(true);
        Assert.True(await game.ActAsync(player, new PriorityAction.ActivateAbility(
            Assert.Single(source.Abilities.OfType<IActivatedAbility>()), [])));
        game.Leave(source, ZoneType.Exile);
        game.MoveOntoBattlefield(player, source);
        game.Script(player).QueueChoice(options => [Assert.Single(options, option => option == ally)]);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, ally.Zone);
        Assert.False(CombatAbilities.HasIndestructible(source));
    }

    [Fact]
    public async Task EveryCasterReturnsALandEvenIfItPaidForTheSpell()
    {
        using var game = AtSeats(4);
        game.Place(game.Alice, "Mana Breach");
        foreach (var player in game.Players)
        {
            game.SetTurn(player);
            var land = (Permanent)game.Place(player, "Forest");
            var spell = game.Place(player, "Llanowar Elves", ZoneType.Hand);
            Assert.True(await game.ActAsync(player, new PriorityAction.ActivateManaAbility(land,
                Assert.Single(land.Abilities.OfType<IManaAbility>()))));
            Assert.True(await game.CastAsync(player, spell));
            await game.ResolveAsync();
            Assert.Contains(land, player.Zones.Hand.CardsView);
            Assert.Equal(ZoneType.Battlefield, spell.Zone);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CurfewRechecksWhatTheEarlierPlayerChose(bool controlChanged)
    {
        using var game = AtSeats(4);
        var player = game.Alice;
        var chosen = (Permanent)game.Place(player, "Grizzly Bears");
        var spare = game.Place(player, "Hill Giant");
        var other = game.Place(game.Bob, "Memnite");
        game.Place(game.Bob, "Hill Giant");
        game.Script(player).QueueChoice(options => [Assert.Single(options, option => option == chosen)]);
        game.Script(game.Bob).QueueChoice(options =>
        {
            if (controlChanged)
            {
                using (game.Game.EnterScope()) chosen.ChangeController(game.Bob);
            }
            else game.Services.Effects.Register(TypeEffects.Becomes(chosen, CardType.Enchantment, [], untilEndOfTurn: true));
            return [Assert.Single(options, option => option == other)];
        });
        game.AddMana(player, "U");
        Assert.True(await game.CastAsync(player, game.Place(player, "Curfew", ZoneType.Hand)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, chosen.Zone);
        Assert.Equal(ZoneType.Battlefield, spare.Zone);
        Assert.Equal(ZoneType.Hand, other.Zone);
    }

    [Fact]
    public async Task ACopyOnTheStackDoesNotTriggerManaBreach()
    {
        using var game = AtSeats(4);
        var player = game.Alice;
        game.Place(game.Bob, "Mana Breach");
        var lands = Enumerable.Range(0, 3).Select(_ => game.Place(player, "Island")).ToList();
        game.AddMana(player, "UUG");
        Assert.True(await game.CastAsync(player, game.Place(player, "Giant Growth", ZoneType.Hand),
            game.Place(player, "Grizzly Bears")));
        var original = Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>());
        Assert.True(await game.CastAsync(player, game.Place(player, "Twincast", ZoneType.Hand), original));
        var copies = game.Record<Majik.Core.Domain.DomainEvents.SpellCopiedEvent>();
        game.Script(player).QueueTargets([]);
        await game.ResolveAsync();
        Assert.Single(copies);
        Assert.Single(lands, land => land.IsPresentOnBattlefield);
        Assert.Equal(2, lands.Count(land => land.Zone == ZoneType.Hand));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GlintHawkChoosesFromTheArtifactsStillHere(bool pay)
    {
        using var game = AtSeats(2);
        var player = game.Alice;
        var first = game.Place(player, "Mind Stone");
        var hawk = game.Place(player, "Glint Hawk", ZoneType.Hand);
        game.MoveOntoBattlefield(player, hawk);
        game.Leave(first, ZoneType.Exile);
        var second = game.Place(player, "Memnite");
        game.Script(player).QueueYesNo(pay);
        await game.ResolveAsync();
        Assert.Equal(pay ? ZoneType.Battlefield : ZoneType.Graveyard, hawk.Zone);
        Assert.Equal(pay ? ZoneType.Hand : ZoneType.Battlefield, second.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheClockItselfCanGoBackAtUpkeep(int seats)
    {
        using var game = AtSeats(seats);
        var clock = game.Place(game.Alice, "Blood Clock");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueYesNo(false);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Hand, clock.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task ATokenCanPayEvenThoughItWillCeaseToExist()
    {
        using var game = AtSeats(4);
        var player = game.Alice;
        var token = (Permanent)game.Place(player, "Grizzly Bears");
        token.MarkAsToken();
        var source = game.Place(player, "Faerie Impostor", ZoneType.Hand);
        game.AddMana(player, "U");
        game.Script(player).QueueYesNo(true);
        Assert.True(await game.CastAsync(player, source));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.DoesNotContain(token, player.Zones.Hand.CardsView);
        Assert.False(token.IsPresentOnBattlefield);
    }

    private static TestGame AtSeats(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
}
