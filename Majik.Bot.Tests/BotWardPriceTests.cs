using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>A spell aimed at a permanent whose ward its caster can't pay is countered (CR 702.21a). Neither bot throws its
/// removal away on one: it names another target, waits for the mana, and keeps the mana for a ward that is waiting to resolve.</summary>
public sealed class BotWardPriceTests
{
    private static TestGame Table(int swamps, int seats = 2, int? life = null)
    {
        var seat = new TestSeat(Life: life, Deck: [.. Enumerable.Repeat("Plains", 20)]);
        var game = new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
        Lands(game, "Swamp", swamps);
        game.SetTurn(game.Alice);
        return game;
    }

    private static void Lands(TestGame game, string name, int count)
    {
        for (var i = 0; i < count; i++) game.Place(game.Alice, name);
    }

    private static async Task<bool> Casts(TestGame game, bool client, ICard spell)
    {
        var context = game.Context(game.Alice);
        bool Wanted(PriorityAction action) => action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, spell);
        return client
            ? LegalActionEnumerator.ForPriority(context, game.Alice).Any(Wanted)
            : Wanted(await new HeuristicBotAgent().ChoosePriorityActionAsync(context));
    }

    private static void Seat(TestGame game, bool client) => game.SetAgent(game.Alice,
        client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent());

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    [InlineData(false, 5)]
    [InlineData(true, 5)]
    public async Task TheBotNamesTheBiggestCreatureItCanPayFor(bool client, int lands)
    {
        using var game = Table(lands);
        var dragon = game.Place(game.Bob, "Archive Dragon");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        (await Casts(game, client, murder)).Should().BeTrue();

        Seat(game, client);
        (await game.CastAsync(game.Alice, murder)).Should().BeTrue();
        await game.ResolveAsync();

        var (dies, lives) = lands == 5 ? (dragon, bears) : (bears, dragon);
        dies.Zone.Should().Be(ZoneType.Graveyard);
        lives.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheBotHoldsItsRemovalUntilItCanPayTheWardToo(bool client, int seats)
    {
        using var game = Table(swamps: 3, seats);
        game.Place(game.Players[^1], "Archive Dragon");
        game.Place(game.Alice, "Grizzly Bears");
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        (await Casts(game, client, murder)).Should().BeFalse("the ward would counter it");

        Lands(game, "Wastes", 1);
        (await Casts(game, client, murder)).Should().BeFalse("one mana short of ward {2}");

        Lands(game, "Wastes", 1);
        (await Casts(game, client, murder)).Should().BeTrue("three for Murder and two for the ward");
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheBotCountsTheWardGivenByAnotherAnkheg(bool client, int seats)
    {
        using var game = Table(swamps: 5, seats);
        var opponent = game.Players[^1];
        game.Place(opponent, "Giant Ankheg");
        var giver = game.Place(opponent, "Giant Ankheg");
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);

        (await Casts(game, client, murder)).Should().BeFalse("both copies of ward {2} apply");
        game.Place(opponent, "Grizzly Bears");
        (await Casts(game, client, murder)).Should().BeFalse("the bears have ward {2} from each Ankheg");

        using var scope = game.Game.EnterScope();
        game.Leave(giver, ZoneType.Graveyard);
        (await Casts(game, client, murder)).Should().BeTrue("each possible target now has only one ward");
        Seat(game, client);
        (await game.CastAsync(game.Alice, murder)).Should().BeTrue();
        await game.ResolveAsync();
        opponent.Zones.Battlefield.GetCards().Should().ContainSingle();
        opponent.Zones.Graveyard.Count.Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotBuildsItsBoardBeforeCastingAnEmptyMyriadGrant(bool client)
    {
        using var game = Table(swamps: 0, seats: 4);
        Lands(game, "Plains", 8);
        var loyalty = game.Place(game.Alice, "Legion Loyalty", ZoneType.Hand);
        game.Place(game.Alice, "Silvercoat Lion", ZoneType.Hand);

        StandingGrantPolicy.Holds(game.Context(game.Alice), loyalty).Should().BeTrue();
        (await Casts(game, client, loyalty)).Should().BeFalse();
        game.Place(game.Alice, "Grizzly Bears");
        if (client)
            (await Casts(game, client, loyalty)).Should().BeTrue();
        else
            StandingGrantPolicy.Holds(game.Context(game.Alice), loyalty).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotHoldsBlackRemovalWhileCreaturesHaveProtectionFromBlack(bool client)
    {
        using var game = Table(swamps: 3, seats: 4);
        game.Place(game.Bob, "Grizzly Bears");
        var grace = game.Place(game.Carol, "Absolute Grace");
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);

        (await Casts(game, client, murder)).Should().BeFalse("the grant reaches the opposing creature");
        game.Leave(grace, ZoneType.Graveyard);
        (await Casts(game, client, murder)).Should().BeTrue();
    }

    // CR 702.116a: both bots take open attacks and accept the copies for the other opponents.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheBotAttacksWithTheMyriadItWasGiven(bool client, int seats)
    {
        using var game = Table(swamps: 0, seats);
        var attacker = (Permanent)game.Place(game.Alice, "Siege Mastodon");
        attacker.ClearSummoningSickness();
        game.Place(game.Alice, "Legion Loyalty");
        Seat(game, client);
        var life = game.Players.Skip(1).ToDictionary(player => player, player => player.LifeTotal);
        await game.RunTurnAsync(game.Alice);
        foreach (var (opponent, start) in life) opponent.LifeTotal.Should().Be(start - 3);
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Should().NotContain(permanent => permanent.IsToken);
    }

    // CR 702.116a, 704.5j: a copy counts where it meets no blocker, once for each myriad, and a legendary one is lost.
    [Fact]
    public void AMyriadIsWorthItsCopiesOnOpenBoards()
    {
        using var game = Table(swamps: 0, seats: 4);
        var attacker = (Permanent)game.Place(game.Alice, "Siege Mastodon");
        var legend = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda");
        game.Place(game.Alice, "Legion Loyalty");
        int Worth(Permanent creature) => WatchedCombatForecast.For(game.Alice)!.ForAttack(creature, game.Bob).InstructionValue;

        Worth(attacker).Should().Be(6, "a 3/5 copy attacks each of the two other opponents");
        Worth(legend).Should().Be(0);
        game.Place(game.Carol, "Grizzly Bears");
        Worth(attacker).Should().Be(3);
        game.Place(game.Alice, "Legion Loyalty");
        Worth(attacker).Should().Be(6);

        using var duel = Table(swamps: 0);
        duel.Place(duel.Alice, "Siege Mastodon");
        duel.Place(duel.Alice, "Legion Loyalty");
        WatchedCombatForecast.For(duel.Alice).Should().BeNull("a two-player game has no other opponent");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotHoldsRemovalUntilItCanDiscardAndPaysWithItsSpareLand(bool client)
    {
        using var game = Table(swamps: 3, seats: 4);
        var smasher = game.Place(game.Players[^1], "Reality Smasher");
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        (await Casts(game, client, murder)).Should().BeFalse();

        game.Services.LandDrops.RecordLandPlayed(game.Alice);
        var spare = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        (await Casts(game, client, murder)).Should().BeTrue();
        Seat(game, client);
        (await game.CastAsync(game.Alice, murder)).Should().BeTrue();
        await game.ResolveAsync();

        smasher.Zone.Should().Be(ZoneType.Graveyard);
        spare.Zone.Should().Be(ZoneType.Graveyard);
        creature.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 601.2h: the card that pays for the spell can't be discarded again for the watched trigger.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotDoesNotCountTheCardItsSpellCosts(bool client)
    {
        using var game = Table(swamps: 0);
        Lands(game, "Mountain", 1);
        game.Place(game.Bob, "Reality Smasher");
        var axe = game.Place(game.Alice, "Lightning Axe", ZoneType.Hand);
        game.Services.LandDrops.RecordLandPlayed(game.Alice);
        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        (await Casts(game, client, axe)).Should().BeFalse("its only other card pays for the spell");

        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        (await Casts(game, client, axe)).Should().BeTrue("one card for the spell and one for the trigger");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManaForTheChosenPriceIsReservedBeforeWard(bool client)
    {
        using var game = Table(swamps: 5);
        Lands(game, "Mountain", 1);
        var guard = game.Place(game.Bob, "Tomakul Honor Guard");
        var axe = game.Place(game.Alice, "Lightning Axe", ZoneType.Hand);
        game.Services.LandDrops.RecordLandPlayed(game.Alice);
        var spare = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        (await Casts(game, client, axe)).Should().BeFalse("its preferred mana branch leaves nothing for ward");

        Lands(game, "Swamp", 2);
        (await Casts(game, client, axe)).Should().BeTrue();
        Seat(game, client);
        (await game.CastAsync(game.Alice, axe)).Should().BeTrue();
        await game.ResolveAsync();

        guard.Zone.Should().Be(ZoneType.Graveyard);
        spare.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BoneShardsCountsTheCreatureItWouldSacrifice(bool client, bool worthIt)
    {
        using var game = Table(swamps: 1);
        var payment = game.Place(game.Alice, "Craw Wurm");
        var target = game.Place(game.Bob, worthIt ? "Ghalta, Primal Hunger" : "Llanowar Elves");
        var spell = game.Place(game.Alice, "Bone Shards", ZoneType.Hand);

        (await Casts(game, client, spell)).Should().Be(worthIt);
        if (worthIt)
        {
            Seat(game, client);
            (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
            await game.ResolveAsync();
        }

        payment.Zone.Should().Be(worthIt ? ZoneType.Graveyard : ZoneType.Battlefield);
        target.Zone.Should().Be(worthIt ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 118.8, 601.2h: with neither way to pay, the spell isn't announced only to be taken back.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASpellWhoseChoiceCannotBePaidIsNotAnnounced(bool client)
    {
        using var game = Table(swamps: 3);
        game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Annihilating Glare", ZoneType.Hand);
        (await Casts(game, client, spell)).Should().BeFalse("it has {B}, but neither {4} more nor anything to sacrifice");

        Lands(game, "Swamp", 2);
        (await Casts(game, client, spell)).Should().BeTrue();
    }

    // CR 119.4: life is no cheap price when an opponent's creatures could then finish the bot.
    [Theory]
    [InlineData(false, 11, true)]
    [InlineData(true, 11, true)]
    [InlineData(false, 12, false)]
    [InlineData(true, 12, false)]
    public async Task LifeIsNotPaidIntoALethalAttack(bool client, int life, bool keepsLife)
    {
        using var game = Table(swamps: 1, life: life);
        Lands(game, "Plains", 1);
        var fodder = (Permanent)game.Place(game.Alice, "Hill Giant");
        fodder.Tap();
        for (var i = 0; i < 2; i++) game.Place(game.Bob, "Craw Wurm");
        var spell = game.Place(game.Alice, "Final Payment", ZoneType.Hand);
        Seat(game, client);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();

        game.Alice.LifeTotal.Should().Be(keepsLife ? life : life - 5);
        fodder.Zone.Should().Be(keepsLife ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 119.4: a player may pay their last life; a bot doesn't, also when life is the only way left to pay.
    [Theory]
    [InlineData(false, 3, false)]
    [InlineData(true, 3, false)]
    [InlineData(false, 4, true)]
    [InlineData(true, 4, true)]
    public async Task TheLastLifeIsNotTheChosenPrice(bool client, int life, bool casts)
    {
        using var game = Table(swamps: 2, life: life);
        game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Bitter Triumph", ZoneType.Hand);

        (await Casts(game, client, spell)).Should().Be(casts);
    }

    // CR 601.2b, 702.21a: a price the bot means to pay with mana leaves less for the ward that waits.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheChosenPriceLeavesTheManaForAWaitingWard(bool client)
    {
        using var game = Table(swamps: 9);
        Lands(game, "Mountain", 1);
        game.Services.LandDrops.RecordLandPlayed(game.Alice);
        var dragon = game.Place(game.Bob, "Archive Dragon");
        game.Place(game.Bob, "Grizzly Bears");
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        var axe = game.Place(game.Alice, "Lightning Axe", ZoneType.Hand);
        game.Place(game.Alice, "Swamp", ZoneType.Hand);
        (await game.CastAsync(game.Alice, murder, dragon)).Should().BeTrue();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Bob,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        game.Services.Stack.Count.Should().Be(2);
        (await Casts(game, client, axe)).Should().BeFalse("six of its seven lands pay for the Axe, and the ward costs {2}");

        Lands(game, "Swamp", 1);
        (await Casts(game, client, axe)).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotKeepsManaForTheNextSpellWhenTheBaseCastIsFree(bool client)
    {
        using var game = Table(swamps: 5);
        var player = game.Alice;
        var target = game.Place(game.Bob, "Grizzly Bears");
        var axe = game.Place(player, "Lightning Axe", ZoneType.Exile);
        var next = game.Place(player, "Night's Whisper", ZoneType.Hand);
        var spare = game.Place(player, "Swamp", ZoneType.Hand);
        game.Services.LandDrops.RecordLandPlayed(player);
        IPlayerAgent bot = client ? new BotPlayerAgent(player, new BotConfig("Default")) : new HeuristicBotAgent();
        var context = game.Context(player);

        await new SpellCastFlow(game.Services.Stack, game.Services.Zones, game.Services.EventBus).CastAsync(
            player, axe, context.SpellDefinitions!(axe, player)!, bot, context,
            alternativeCost: new CastFromExileAlternativeCost("Cast without paying its mana cost", ManaCost.Zero),
            payment: CastPayment.InFlow(PaymentContext.For(player)), byEffect: EffectCast.WithoutPaying());
        spare.Zone.Should().Be(ZoneType.Graveyard);
        next.Zone.Should().Be(ZoneType.Hand);
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Should().OnlyContain(land => !land.IsTapped);
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotKeepsTheCardForADiscardThatIsWaiting(bool client)
    {
        using var game = Table(swamps: 6);
        game.Services.LandDrops.RecordLandPlayed(game.Alice);
        var smasher = game.Place(game.Bob, "Reality Smasher");
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        var next = game.Place(game.Alice, "Cast Down", ZoneType.Hand);
        game.Place(game.Alice, "Swamp", ZoneType.Hand);
        (await game.CastAsync(game.Alice, murder, smasher)).Should().BeTrue();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Bob,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        game.Services.Stack.Count.Should().Be(2);
        game.Leave(smasher, ZoneType.Exile);
        game.Place(game.Bob, "Reality Smasher");
        (await Casts(game, client, next)).Should().BeFalse("the first trigger takes the spare card");

        game.Place(game.Alice, "Swamp", ZoneType.Hand);
        (await Casts(game, client, next)).Should().BeTrue("one card for each trigger");
    }

    // The printed trigger watches spells only, so an ability needs no card.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATriggeredAbilityNeedsNoCardToDiscard(bool client)
    {
        using var game = Table(swamps: 0);
        Lands(game, "Island", 3);
        var smasher = game.Place(game.Bob, "Reality Smasher");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var jellyfish = game.Place(game.Alice, "Man-o'-War", ZoneType.Hand);
        Seat(game, client);
        (await game.CastAsync(game.Alice, jellyfish)).Should().BeTrue();
        await game.ResolveAsync();

        smasher.Zone.Should().Be(ZoneType.Hand);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotMakesTheZombieBeforeExilingItsGraveyardSource(bool client)
    {
        using var game = Table(swamps: 4, seats: 4);
        var bridge = game.Place(game.Alice, "Bridge from Below", ZoneType.Graveyard);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Players[^1], "Grizzly Bears");
        var wrath = game.Place(game.Alice, "Damnation", ZoneType.Hand);
        (await game.CastAsync(game.Alice, wrath)).Should().BeTrue();
        Seat(game, client);
        await game.ResolveAsync();

        bridge.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Battlefield.CardsView.Should().ContainSingle(card => card.Name == "Zombie Token");
    }

    // CR 605.3a: the ward is paid with any source the bot would activate, also one that auto-pay leaves to the player.
    [Theory]
    [InlineData(false, "Lotus Petal")]
    [InlineData(true, "Lotus Petal")]
    [InlineData(false, "Springleaf Drum")]
    [InlineData(true, "Springleaf Drum")]
    [InlineData(false, "Sunken Ruins")]
    [InlineData(true, "Sunken Ruins")]
    public async Task TheBotCountsTheManaItMakesByHand(bool client, string source)
    {
        using var game = Table(swamps: 4);
        var dragon = game.Place(game.Bob, "Archive Dragon");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, source);
        game.Alice.PaysManaAsABot = true;
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        (await Casts(game, client, murder)).Should().BeTrue("three for Murder and two for the ward");

        Seat(game, client);
        (await game.CastAsync(game.Alice, murder)).Should().BeTrue();
        await game.ResolveAsync();

        dragon.Zone.Should().Be(ZoneType.Graveyard, "the ward was paid");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotDoesNotCountACreatureItWouldNotSacrificeForMana(bool client)
    {
        using var game = Table(swamps: 4);
        game.Place(game.Bob, "Archive Dragon");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Phyrexian Altar");
        game.Alice.PaysManaAsABot = true;
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        (await Casts(game, client, murder)).Should().BeFalse("the ward would counter it");
    }

    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 5)]
    [InlineData(false, 7)]
    [InlineData(true, 7)]
    public async Task TheBotKeepsTheManaForAWardThatIsWaiting(bool client, int swamps)
    {
        using var game = Table(swamps);
        var dragon = game.Place(game.Bob, "Archive Dragon");
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        Seat(game, client);
        (await game.CastAsync(game.Alice, murder)).Should().BeTrue();

        // The ward trigger goes on the stack, and the bot has priority with another removal in hand.
        var giant = game.Place(game.Bob, "Hill Giant");
        game.Place(game.Alice, "Cast Down", ZoneType.Hand);
        await game.ResolveAsync();

        dragon.Zone.Should().Be(ZoneType.Graveyard, "the ward was paid");
        giant.Zone.Should().Be(swamps == 7 ? ZoneType.Graveyard : ZoneType.Battlefield, "Cast Down waits for two more mana");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASpellThatCantBeCounteredNeedsNoManaForTheWard(bool client)
    {
        using var game = Table(swamps: 1);
        Lands(game, "Forest", 1);
        var guard = game.Place(game.Bob, "Tomakul Honor Guard");
        var decay = game.Place(game.Alice, "Abrupt Decay", ZoneType.Hand);
        (await Casts(game, client, decay)).Should().BeTrue();

        Seat(game, client);
        (await game.CastAsync(game.Alice, decay)).Should().BeTrue();
        await game.ResolveAsync();

        guard.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATriggeredAbilityNamesTheCreatureWhoseWardIsPaid(bool client)
    {
        using var game = Table(swamps: 0);
        Lands(game, "Island", 3);
        var dragon = game.Place(game.Bob, "Archive Dragon");
        var giant = game.Place(game.Bob, "Hill Giant");
        var jellyfish = game.Place(game.Alice, "Man-o'-War", ZoneType.Hand);
        Seat(game, client);
        (await game.CastAsync(game.Alice, jellyfish)).Should().BeTrue();
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Hand);
        dragon.Zone.Should().Be(ZoneType.Battlefield);
    }
}
