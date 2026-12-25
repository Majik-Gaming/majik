using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 702.33: a kicked instant keeps its kicked instruction however it is cast, paid for, copied or restored.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("the cost changers and targets that a kicked cast meets")]
public sealed class KickedSpellPathsInAGameTests
{
    private const string Tear = "Tear Asunder";

    private static async Task<bool> CastKicked(TestGame game, Card card, object target, IAlternativeCost? way = null)
    {
        game.Script(game.Alice).QueueTargets([target]);
        return await game.ActAsync(game.Alice, new PriorityAction.CastSpell(
            card, [], AlternativeCost: way, AdditionalCosts: [PrintedCastCosts.Kicker(card)!]));
    }

    // CR 118.9, 702.33: without paying its mana cost, the kicker is still paid and the kicked instruction is done.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CastWithoutPayingItsManaCost_ItIsKickedByPayingTheKickerOnly(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var giant = game.Place(game.Bob, "Hill Giant", ZoneType.Battlefield);
        var card = (Card)game.Place(game.Alice, Tear, ZoneType.Exile);
        game.SetTurn(game.Alice);
        ExilePlayPermission.Grant(card, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, 1).Single(cast => cast.Card == card).Cost;
        game.AddMana(game.Alice, "1B");

        (await CastKicked(game, card, giant, way)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 601.2f: an increase and a reduction apply to the total with the kicker in it.
    [Theory]
    [InlineData("Thalia, Guardian of Thraben", 3, 2)]
    [InlineData("Thalia, Guardian of Thraben", 3, 4)]
    [InlineData("Goblin Electromancer", 1, 2)]
    [InlineData("Goblin Electromancer", 1, 4)]
    public async Task ACostChangeAppliesToTheKickedTotal(string changer, int generic, int seats)
    {
        // {1}{G} and the kicker {1}{B}: one more with Thalia, one less with Electromancer.
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var giant = game.Place(game.Bob, "Hill Giant", ZoneType.Battlefield);
        game.Place(game.Alice, changer);
        var card = (Card)game.Place(game.Alice, Tear, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "BG");
        if (generic > 1) game.AddMana(game.Alice, (generic - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));

        (await CastKicked(game, card, giant)).Should().BeFalse("one mana short");
        card.Zone.Should().Be(ZoneType.Hand);
        game.Services.Stack.GetAll().Should().BeEmpty();

        game.AddMana(game.Alice, "1");
        (await CastKicked(game, card, giant)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Exile);
    }

    // The deleted factory tests' cases: each way may target what its words name.
    [Theory]
    [InlineData(Tear, true, "Sol Ring")]
    [InlineData(Tear, false, "Circle of Protection: Red")]
    [InlineData("Bloodchief's Thirst", true, "Jace Beleren")]
    public async Task EachWayDoesItsOwnInstruction(string name, bool kicked, string targetName)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, targetName, ZoneType.Battlefield);
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "GGBBBB");
        game.Script(game.Alice).QueueTargets([target]);

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(
            card, [], AdditionalCosts: kicked ? [PrintedCastCosts.Kicker(card)!] : []))).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(name == Tear ? ZoneType.Exile : ZoneType.Graveyard);
    }

    // CR 800.4a, 608.2b: the only target leaves with its owner, so nothing of the kicked spell happens.
    [Fact]
    public async Task TheTargetsOwnerConceding_TheKickedSpellDoesNothing()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var foe = game.Players[^1];
        var giant = game.Place(foe, "Hill Giant", ZoneType.Battlefield);
        var card = (Card)game.Place(game.Alice, "Into the Roil", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UU");
        game.AddMana(game.Alice, "2");
        (await CastKicked(game, card, giant)).Should().BeTrue();
        var hand = game.Alice.Zones.Hand.GetCards().Count();

        _ = game.Game.ConcedeWhenNextChecked(foe);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().HaveCount(hand);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 707.10: a fork's kicked spell is still the kicked one, and the live game is left alone.
    [Fact]
    public async Task AForkResolvesTheKickedInstruction()
    {
        using var live = new TestGame();
        var giant = live.Place(live.Bob, "Hill Giant", ZoneType.Battlefield);
        var card = (Card)live.Place(live.Alice, Tear, ZoneType.Hand);
        live.SetTurn(live.Alice);
        live.AddMana(live.Alice, "BG");
        live.AddMana(live.Alice, "2");
        (await CastKicked(live, card, giant)).Should().BeTrue();

        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        fork.State.CardMap[giant.InstanceId].Zone.Should().Be(ZoneType.Exile);
        giant.Zone.Should().Be(ZoneType.Battlefield);
        await live.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 734.1, then a saved game: a kicked cast cancelled at payment leaves nothing kicked behind, and the same card cast
    // kicked afterwards is restored as the kicked spell.
    [Fact]
    public async Task CancelledAtPayment_ThenCastKickedAndSaved_ReplaysAsKicked()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var game = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, Tear);
        var giant = table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        table.PreferTargets.Add(giant.InstanceId);
        var cancelled = false;
        table.CancelAt = _ => !cancelled && (cancelled = true);
        GameSnapshot? onStack = null;

        await table.RunAsync(prompt =>
        {
            if (card.Zone == ZoneType.Stack) onStack ??= game.SaveSnapshot();
            var kicked = prompt.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == card.InstanceId && o.Kind == "Kicked");
            return kicked is null ? null : new CastSpellCommand(card.InstanceId, [], null, null, kicked.Id);
        });

        table.Problems.Should().BeEmpty();
        cancelled.Should().BeTrue();
        giant.Zone.Should().Be(ZoneType.Exile);
        onStack.Should().NotBeNull();

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(onStack))!, () => Position().Facade)
            .WaitAsync(HangGuard.Bound);
        replay.LiveStack.GetAll().Should().ContainSingle()
            .Which.Should().BeOfType<Majik.Core.Spells.Spell>().Which.WasKicked.Should().BeTrue();
    }

    // CR 707.10c: the copy's new target is one the kicked words name, and for a copy of an unkicked spell one the printed do.
    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    public async Task ACopyChoosesNewTargetsAmongThoseOfTheWayItWasCast(bool kicked, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var giant = game.Place(game.Bob, "Hill Giant", ZoneType.Battlefield);
        var bears = game.Place(game.Bob, "Grizzly Bears", ZoneType.Battlefield);
        var ring = game.Place(game.Bob, "Sol Ring", ZoneType.Battlefield);
        var stone = game.Place(game.Bob, "Mind Stone", ZoneType.Battlefield);
        var card = (Card)game.Place(game.Alice, Tear, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "GG");
        if (kicked) game.AddMana(game.Alice, "BB");
        var (first, second) = kicked ? (giant, bears) : (ring, stone);
        game.Script(game.Alice).QueueTargets([first]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(
            card, [], AdditionalCosts: kicked ? [PrintedCastCosts.Kicker(card)!] : []))).Should().BeTrue();

        // Bob could pay the kicker: his copy is still kicked only if the spell was.
        game.AddMana(game.Bob, "BBRR");
        var copier = game.Place(game.Bob, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.Script(game.Bob).QueueTargets([game.Services.Stack.GetAll().Single()]);
        game.Script(game.Bob).QueueTargets([second]);
        (await game.CastAsync(game.Bob, copier)).Should().BeTrue();
        await game.ResolveAsync();

        object[] named = kicked ? [giant, bears, ring, stone] : [ring, stone];
        game.Script(game.Bob).TargetRequestsSeen[^1].LegalCandidates.Should().BeSubsetOf(named).And.Contain(second);
        new[] { giant, bears, ring, stone }.Where(permanent => permanent.Zone == ZoneType.Exile)
            .Should().BeEquivalentTo([first, second]);
    }

    // CR 115.7a: the target is changed to another that the kicked words name.
    [Fact]
    public async Task ATargetChangedWhileItIsOnTheStackIsJudgedByTheKickedWords()
    {
        using var game = new TestGame();
        var giant = game.Place(game.Bob, "Hill Giant", ZoneType.Battlefield);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var card = (Card)game.Place(game.Alice, Tear, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "GGBB");
        (await CastKicked(game, card, giant)).Should().BeTrue();

        var forest = game.Place(game.Bob, "Forest", ZoneType.Battlefield);
        var change = new TargetChange(game.Services.Stack.GetAll().Single(), game.Context(game.Bob));
        change.TryApply([forest], TargetChangeKind.All).Should().BeFalse("a land is no nonland permanent");
        change.TryApply([bears], TargetChangeKind.All).Should().BeTrue("a creature is one, and the unkicked words name none");
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Exile);
        giant.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 702.33a, 702.34a: flashback is paid with the kicker, and the kicked words choose the target.
    [Fact]
    public async Task CastWithAGrantedFlashback_ItIsKickedAndExiled()
    {
        using var game = new TestGame();
        var giant = game.Place(game.Bob, "Hill Giant", ZoneType.Battlefield);
        var card = (Card)game.Place(game.Alice, Tear, ZoneType.Graveyard);
        game.SetTurn(game.Alice);
        var mage = game.Place(game.Alice, "Snapcaster Mage", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        game.Script(game.Alice).QueueTargets([card]);
        (await game.CastAsync(game.Alice, mage)).Should().BeTrue();
        await game.ResolveAsync();

        game.AddMana(game.Alice, "GGBB");
        (await CastKicked(game, card, giant, new FlashbackAlternativeCost(card.RuntimeFlashbackCost!))).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Exile);
        card.Zone.Should().Be(ZoneType.Exile);
    }

    private const int Seed = 33;

    private static LiveTable Position()
    {
        var table = LiveTable.Create(new Seat(Hand: [Tear], Battlefield: ["Forest", "Forest", "Swamp", "Swamp"]),
            new Seat(Battlefield: ["Hill Giant"]));
        table.KeepOpeningHands = true;
        return table;
    }
}
