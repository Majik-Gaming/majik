using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A modal spell keeps its chosen mode, and that mode's targets alone, however it is cast, copied, forked or
/// restored (CR 601.2b, 601.2c, 608.2b, 700.2, 707.10).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("the casts, copies and targets that one chosen mode meets")]
public sealed class ModalSpellPathsInAGameTests
{
    private const string Abrade = "Abrade";
    private const int Creature = 0;
    private const int Artifact = 1;

    private static (TestGame Game, Card Spell, ICard Bears, ICard Ring, ICard Stone) Table(ZoneType from = ZoneType.Hand)
    {
        var game = new TestGame();
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var ring = game.Place(game.Bob, "Sol Ring");
        var stone = game.Place(game.Bob, "Mind Stone");
        var spell = (Card)game.Place(game.Alice, Abrade, from);
        game.SetTurn(game.Alice);
        return (game, spell, bears, ring, stone);
    }

    private static async Task<bool> Cast(TestGame game, Card spell, int mode, ICard target, IAlternativeCost? way = null)
    {
        game.Script(game.Alice).QueueMode(mode);
        game.Script(game.Alice).QueueTargets([target]);
        return await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: way));
    }

    // CR 601.2c, 700.2c: the chosen mode's targets are the only ones asked for.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyTheChosenModesTargetsAreAskedFor(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var (game, spell, bears, ring, _) = Table();
        using var owned = game;
        game.AddMana(game.Alice, "{1}{R}");

        (await Cast(game, spell, Artifact, ring)).Should().BeTrue();

        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().Contain(ring).And.NotContain(bears);
        await game.ResolveAsync();
        ring.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 608.2b: the chosen mode's only target is gone, so the spell does not resolve, whatever the other mode could reach.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheChosenModesTargetGone_NothingHappens(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var (game, spell, bears, ring, stone) = Table();
        using var owned = game;
        game.AddMana(game.Alice, "{1}{R}");
        (await Cast(game, spell, Artifact, ring)).Should().BeTrue();

        using (game.Game.EnterScope()) game.Services.Zones.MoveCardTo(ring, ZoneType.Hand);
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        stone.Zone.Should().Be(ZoneType.Battlefield);
        bears.Zone.Should().Be(ZoneType.Battlefield);
        ((Creature)bears).Damage.Should().Be(0);
    }

    // CR 700.2g, 707.10c: the copy has the same mode, and its new target is one that mode names.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyKeepsTheMode_AndChoosesItsNewTargetWithinIt(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var (game, spell, bears, ring, stone) = Table();
        using var owned = game;
        game.AddMana(game.Alice, "{1}{R}");
        (await Cast(game, spell, Artifact, ring)).Should().BeTrue();

        game.AddMana(game.Bob, "{R}{R}");
        var copier = game.Place(game.Bob, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.Script(game.Bob).QueueTargets([game.Services.Stack.GetAll().Single()]);
        game.Script(game.Bob).QueueTargets([stone]);
        (await game.CastAsync(game.Bob, copier)).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Bob).TargetRequestsSeen[^1].LegalCandidates.Should().Contain(stone).And.NotContain(bears);
        stone.Zone.Should().Be(ZoneType.Graveyard);
        ring.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 118.9, 700.2: without paying its mana cost, the mode is still chosen.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CastWithoutPayingItsManaCost_TheModeIsStillChosen(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var (game, spell, bears, ring, _) = Table(ZoneType.Exile);
        using var owned = game;
        ExilePlayPermission.Grant(spell, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, 1).Single(cast => cast.Card == spell).Cost;

        (await Cast(game, spell, Artifact, ring, way)).Should().BeTrue();
        await game.ResolveAsync();

        ring.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 702.34a, 700.2: from the graveyard with flashback, the mode is chosen again.
    [Fact]
    public async Task CastFromTheGraveyardWithFlashback_TheModeIsChosen()
    {
        var (game, spell, bears, ring, _) = Table(ZoneType.Graveyard);
        using var owned = game;
        var mage = game.Place(game.Alice, "Snapcaster Mage", ZoneType.Hand);
        game.AddMana(game.Alice, "{U}{U}");
        game.Script(game.Alice).QueueTargets([spell]);
        (await game.CastAsync(game.Alice, mage)).Should().BeTrue();
        await game.ResolveAsync();

        game.AddMana(game.Alice, "{1}{R}");
        (await Cast(game, spell, Artifact, ring, new FlashbackAlternativeCost(spell.RuntimeFlashbackCost!))).Should().BeTrue();
        await game.ResolveAsync();

        ring.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);
        spell.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 601.2b: X is announced with the mode, and each mode that reads it reads it.
    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 1)]
    public async Task XIsReadByTheChosenMode(int seats, int mode)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        using var game = new TestGame(deck, deck);
        var spell = (Card)game.Place(game.Alice, "Invoke the Firemind", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{U}{U}{R}{C}{C}{C}");
        game.Script(game.Alice).QueueMode(mode);
        game.Script(game.Alice).QueueX(3);
        if (mode == 1) game.Script(game.Alice).QueueTargets([game.Bob]);
        var (hand, life) = (game.Alice.Zones.Hand.GetCards().Count(), game.Bob.LifeTotal);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Count().Should().Be(hand - 1 + (mode == 0 ? 3 : 0));
        game.Bob.LifeTotal.Should().Be(life - (mode == 1 ? 3 : 0));
    }

    // CR 707.10: a fork, and a fork of the fork, resolve the chosen mode, and the live game is left alone.
    [Fact]
    public async Task AForkAndItsFork_ResolveTheChosenMode()
    {
        var (live, spell, bears, ring, _) = Table();
        using var owned = live;
        live.AddMana(live.Alice, "{1}{R}");
        (await Cast(live, spell, Artifact, ring)).Should().BeTrue();

        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var again = SandboxGame.From(fork.State.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            fork.State.Stack, fork.State.TurnState, EmbeddedCardRepository.Shared);
        again.State.IsComplete.Should().BeTrue();
        using (again.Driver.Open()) await again.Driver.PriorityRoundAsync();

        again.State.CardMap[fork.State.CardMap[ring.InstanceId].InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        ring.Zone.Should().Be(ZoneType.Battlefield);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        fork.State.CardMap[ring.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        await live.ResolveAsync();
        ring.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    private const int Seed = 33;

    private static LiveTable Position()
    {
        var table = LiveTable.Create(new Seat(Hand: [Abrade], Battlefield: ["Mountain", "Mountain"]),
            new Seat(Battlefield: ["Grizzly Bears", "Sol Ring"]));
        table.KeepOpeningHands = true;
        return table;
    }

    // A saved game taken with the mode question open, and one with the spell on the stack, replay as they stood.
    [Fact]
    public async Task SavedAtTheModeQuestion_AndOnTheStack_ReplaysAsItStood()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var game = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Abrade);
        var ring = table.In(table.Bob, ZoneType.Battlefield, "Sol Ring");
        table.PreferTargets.Add(ring.InstanceId);
        GameSnapshot? atQuestion = null;
        GameSnapshot? onStack = null;
        table.ModeAnswer = Artifact;
        table.Observe = prompt =>
        {
            if (prompt.ModeOptions is { Count: > 0 }) atQuestion ??= game.SaveSnapshot();
        };

        await table.RunAsync(prompt =>
        {
            if (spell.Zone == ZoneType.Stack) onStack ??= game.SaveSnapshot();
            return prompt.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == spell.InstanceId) is { } option
                ? new CastSpellCommand(spell.InstanceId, [], null, null, option.Id)
                : null;
        });

        table.Problems.Should().BeEmpty();
        ring.Zone.Should().Be(ZoneType.Graveyard);
        atQuestion.Should().NotBeNull();
        onStack.Should().NotBeNull();
        foreach (var saved in new[] { atQuestion!, onStack! })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            using var replay = await GameFacade.FromSnapshot(
                JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!, () => Position().Facade)
                .WaitAsync(HangGuard.Bound);
            replay.LiveStack.GetAll().Should().HaveCount(ReferenceEquals(saved, onStack) ? 1 : 0);
        }
    }
}
