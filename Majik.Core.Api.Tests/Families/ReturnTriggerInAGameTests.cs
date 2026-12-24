using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The return-to-hand rows of the trigger product on printed cards (CR 400.3, 608.2b, 608.2d): what comes back, to whose
/// hand, and when nothing does.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("what an entry return may take and to whose hand, a bot's choice, and a player leaving while asked")]
public sealed class ReturnTriggerInAGameTests
{
    private const string Skyfisher = "Kor Skyfisher";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenPermanentChosenGoesToItsOwnersHand(int seats)
    {
        using var game = Table(seats);
        var owner = game.Players[^1];
        var stolen = (Permanent)game.Place(owner, "Hill Giant");
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Alice));
        game.Script(game.Alice).QueueFromBattlefield(stolen);

        var fisher = await Cast(game, Skyfisher, "WC");

        owner.Zones.Hand.GetCards().Should().Equal(stolen);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        fisher.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task WithNothingElseTheSkyfisherReturnsItself()
    {
        using var game = new TestGame();

        var fisher = await Cast(game, Skyfisher, "WC");

        game.Alice.Zones.Hand.GetCards().Should().Equal(fisher);
    }

    // CR 111.7: a token returned to a hand ceases to exist.
    [Fact]
    public async Task AReturnedTokenIsGone()
    {
        using var game = new TestGame();
        var token = TokenFactory.CreateCopies((Permanent)game.Place(game.Bob, "Memnite"), game.Alice, 1, game.Services.Zones)
            .Single();
        game.Script(game.Alice).QueueFromBattlefield(token);

        await Cast(game, Skyfisher, "WC");

        token.Zone.Should().NotBe(ZoneType.Battlefield);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    // CR 105.2: "a white or blue creature you control" offers those alone, the source among them.
    [Fact]
    public async Task OnlyCreaturesOfTheNamedColoursAreOffered()
    {
        using var game = new TestGame();
        var wizard = game.Place(game.Alice, "Fugitive Wizard");
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var foes = game.Place(game.Bob, "Elite Vanguard");
        List<ICard> offered = [];
        game.Script(game.Alice).QueueFromBattlefield(cards =>
        {
            offered = [.. cards];
            return (Permanent)wizard;
        });

        var drake = await Cast(game, "Silver Drake", "WUC");

        offered.Should().BeEquivalentTo([wizard, (ICard)drake]);
        offered.Should().NotContain([bears, foes]);
        wizard.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 702.16b: the source is blue, so protection from blue keeps a creature from being chosen.
    [Fact]
    public async Task AManOWarCannotTargetAProtectedCreature()
    {
        using var game = new TestGame();
        var stag = game.Place(game.Bob, "Great Sable Stag");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        IReadOnlyList<object>? seen = null;
        game.Script(game.Alice).OtherTargets = request => { seen = request.LegalCandidates; return [bears]; };

        await Cast(game, "Man-o'-War", "UCC");

        seen.Should().Contain(bears).And.NotContain(stag);
        bears.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 115.1, 603.3d: with no other creature the mandatory target is the source itself.
    [Fact]
    public async Task AManOWarAloneReturnsItself()
    {
        using var game = new TestGame();
        game.Script(game.Alice).OtherTargets = request => [.. request.LegalCandidates];

        var war = await Cast(game, "Man-o'-War", "UCC");

        game.Alice.Zones.Hand.GetCards().Should().Equal(war);
    }

    // CR 608.2b: one of two targets is gone as the ability resolves; the other is returned.
    [Fact]
    public async Task WithOneOfTwoTargetsGoneTheOtherIsReturned()
    {
        using var game = Table(4);
        var (bears, giant) = (game.Place(game.Bob, "Grizzly Bears"), game.Place(game.Bob, "Hill Giant"));
        game.Script(game.Alice).QueueTargets([bears, giant]);
        await TargetedTriggerRowInAGameTests.Trigger(game, "return two target creatures to their owners' hands");

        game.Leave((Permanent)bears, ZoneType.Exile);
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Exile);
        giant.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 704.5j, 113.7a: the second legend goes to the graveyard before its trigger is put on the stack, and it resolves.
    [Fact]
    public async Task ALegendRuleLoserStillReturnsItsTarget()
    {
        using var game = new TestGame();
        var first = game.Place(game.Alice, "Pelia, Immortal Innovator");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([bears]);

        await Cast(game, "Pelia, Immortal Innovator", "UCCCCCC");

        bears.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Battlefield.GetCards().Where(card => card.Name == first.Name).Should().ContainSingle();
    }

    // CR 601.2: a bot holds a permanent whose own entry would only take itself back, and casts it once it has another.
    [Fact]
    public void ABotWaitsToCastTheSkyfisherUntilItHasAnotherPermanent()
    {
        using var game = new TestGame();
        var fisher = game.Place(game.Alice, Skyfisher, ZoneType.Hand);

        using (game.Game.EnterScope())
        {
            EntryReturnPolicy.WorthCasting(fisher, game.Alice, game.Context(game.Alice)).Should().BeFalse();
            game.Place(game.Alice, "Plains");
            EntryReturnPolicy.WorthCasting(fisher, game.Alice, game.Context(game.Alice)).Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlayerConcedingWhileTheChoiceIsAskedEndsCleanly(bool controller)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Skyfisher], Battlefield: ["Plains", "Plains", "Hill Giant"]),
            new Seat(), new Seat(), new Seat());
        var fisher = table.In(table.Alice, ZoneType.Hand, Skyfisher);
        var giant = table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        using var live = table.Facade;
        Task? concession = null;
        table.PreferNames.Add("Hill Giant");
        table.CancelPrompt = prompt =>
        {
            if (concession is not null || prompt.PlayerId != table.Alice.Id || live.LiveStack.CurrentlyResolving is null)
                return false;
            concession = live.ConcedeAsync(controller ? table.Alice.Id : table.Carol.Id);
            return controller;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(fisher)));

        table.Problems.Should().BeEmpty();
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        live.LiveStack.GetAll().Should().BeEmpty();
        giant.Zone.Should().Be(controller ? giant.Zone : ZoneType.Hand);
    }

    // CR 608.2b: any creature may be chosen, an opponent's or your own; one that left before resolution stays where it went.
    [Theory]
    [InlineData("Man-o'-War", "UCC")]
    [InlineData("Aether Adept", "UUC")]
    public async Task TheEntryReturnTakesAnyCreatureStillThere(string name, string mana)
    {
        foreach (var (yours, gone) in new[] { (false, false), (true, false), (false, true) })
        {
            using var game = new TestGame();
            var bears = (Permanent)game.Place(yours ? game.Alice : game.Bob, "Grizzly Bears");
            var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            game.SetTurn(game.Alice);
            game.AddMana(game.Alice, mana);
            game.Script(game.Alice).OtherTargets = _ => [bears];
            (await game.CastAsync(game.Alice, card)).Should().BeTrue();
            // The target leaves as Alice receives priority with the trigger on the stack.
            var left = false;
            if (gone)
                for (var i = 0; i < 2; i++)
                    game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
                    {
                        if (card.Zone == ZoneType.Battlefield && bears.Zone == ZoneType.Battlefield)
                        {
                            game.Leave(bears, ZoneType.Graveyard);
                            left = true;
                        }

                        return PriorityAction.Pass;
                    });

            await game.ResolveAsync();

            left.Should().Be(gone);
            bears.Zone.Should().Be(gone ? ZoneType.Graveyard : ZoneType.Hand);
            if (!gone) bears.Owner!.Zones.Hand.GetCards().Should().Equal(bears);
        }
    }

    // CR 608.2c, 608.2d: as much as can be done, and lands of your own only.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task KhalniGemReturnsTwoOfYourLandsOrAsManyAsThereAre(int lands)
    {
        using var game = new TestGame();
        var mine = Enumerable.Range(0, lands).Select(_ => (Permanent)game.Place(game.Alice, "Island")).ToList();
        var foes = (Permanent)game.Place(game.Bob, "Forest");
        if (lands > 2)
            foreach (var land in mine.Take(2)) game.Script(game.Alice).QueueFromBattlefield(land);

        var gem = await Cast(game, "Khalni Gem", "CCCC");

        game.Alice.Zones.Hand.GetCards().Should().BeEquivalentTo(mine.Take(2));
        mine.Skip(2).Should().OnlyContain(land => land.Zone == ZoneType.Battlefield);
        foes.Zone.Should().Be(ZoneType.Battlefield);
        gem.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public void KhalniGemAddsTwoManaOfAnyOneColour()
    {
        using var game = new TestGame();
        var gem = (Permanent)game.Place(game.Alice, "Khalni Gem");

        var made = gem.Abilities.OfType<ManaAbility>().Select(a => a.ManaGenerated)
            .Select(m => (m.White, m.Blue, m.Black, m.Red, m.Green)).ToList();

        made.Should().BeEquivalentTo(new[] { (2, 0, 0, 0, 0), (0, 2, 0, 0, 0), (0, 0, 2, 0, 0), (0, 0, 0, 2, 0), (0, 0, 0, 0, 2) });
    }

    // CR 603.5: a bot declines a "you may" return that would take only its own, and takes an opponent's.
    [Theory]
    [InlineData("Rescuer Chwinga", false)]
    [InlineData("Separatist Voidmage", false)]
    [InlineData("Separatist Voidmage", true)]
    public async Task ABotTakesBackOnlyAnOpponentsCreature(string name, bool opposing)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 7)));
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var theirs = opposing ? game.Place(game.Bob, "Hill Giant") : null;
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        game.Enter(game.Alice, (Permanent)card);

        await game.ResolveAsync();

        mine.Zone.Should().Be(ZoneType.Battlefield);
        card.Zone.Should().Be(ZoneType.Battlefield);
        theirs?.Zone.Should().Be(ZoneType.Hand);
    }

    private static TestGame Table(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static async Task<Permanent> Cast(TestGame game, string name, string mana)
    {
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
        await game.ResolveAsync();
        return card;
    }
}
