using System.Collections.Frozen;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(CombatHitPlayExiledFamily.FamilyName)]
public sealed class CombatHitPlayExiledInAGameTests
{
    private const string Ursine = "Evercoat Ursine";
    private const string First = "Grizzly Bears";
    private const string Second = "Hill Giant";
    private const string Land = "Forest";
    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachCombatHitMakesExactlyOnePlay_LeavingTheSecondCardForALaterHit(int seats)
    {
        using var game = Table(seats);
        var (bear, first, second) = await EnterAndHide(game, First, Second);
        var script = game.Script(game.Alice);
        script.QueueMode(0);
        script.QueueYesNo(true);
        bear.ClearSummoningSickness();
        script.QueueAttackers(new CombatPlan([new(bear, game.Bob)]));
        await game.RunTurnAsync(game.Alice, turn: 2);

        first.Zone.Should().Be(ZoneType.Battlefield);
        AssertHidden(second, game.Alice, game.Players.Skip(1));
        game.Bob.LifeTotal.Should().Be(14);

        var nextDefender = seats == 4 ? game.Players[3] : game.Bob;
        script.QueueAttackers(new CombatPlan([new(bear, nextDefender)]));
        await game.RunTurnAsync(game.Alice, turn: 3);

        second.Zone.Should().Be(ZoneType.Battlefield);
        nextDefender.LifeTotal.Should().Be(seats == 4 ? 14 : 8);
        if (seats == 4) game.Carol.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task DecliningPreservesBothLinks_AndOnlyPlayableChoicesAreOffered()
    {
        using var game = Table(4, Land, Second);
        var (bear, land, giant) = await EnterAndHide(game, Land, Second);
        var script = game.Script(game.Alice);
        script.QueueMode(2); // Done after the two legal options.
        Hit(game, bear, game.Bob);
        await game.ResolveAsync();
        AssertHidden(land, game.Alice, game.Players.Skip(1));
        AssertHidden(giant, game.Alice, game.Players.Skip(1));

        game.SetTurn(game.Bob, StepStateType.CombatDamage, 2);
        script.QueueYesNo(true); // Only the spell can be played during Bob's turn.
        Hit(game, bear, game.Bob);
        await game.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Battlefield);
        AssertHidden(land, game.Alice, game.Players.Skip(1));

        game.SetTurn(game.Alice, StepStateType.CombatDamage, 3);
        game.Services.LandDrops.SeedDropsUsed(game.Alice, 1);
        Hit(game, bear, game.Carol);
        game.Services.Triggers.PendingCount.Should().Be(1, "the condition checks for linked cards even if none can be played");
        await game.ResolveAsync();
        AssertHidden(land, game.Alice, game.Players.Skip(1));

        game.SetTurn(game.Alice, StepStateType.CombatDamage, 4);
        game.Services.LandDrops.ResetTurn();
        script.QueueYesNo(true);
        Hit(game, bear, game.Carol);
        await game.ResolveAsync();
        land.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.LandDrops.DropsUsedThisTurn(game.Alice).Should().Be(1);

        Hit(game, bear, game.Carol);
        game.Services.Triggers.PendingCount.Should().Be(0, "the intervening condition checks again on every hit");
    }

    [Fact]
    public async Task AnotherIncarnationCannotBorrowTheOldLinks_AndTheWaitingFiringKeepsThem()
    {
        using var game = Table(4);
        var (bear, first, second) = await EnterAndHide(game, First, Second);
        var oldSource = bear.Ref;
        Hit(game, bear, game.Bob);
        game.Leave(bear, ZoneType.Exile);
        game.Services.Zones.MoveCard(bear, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        bear.Ref.Should().NotBe(oldSource);
        game.Services.Triggers.PendingCount.Should().Be(3, "there is one old firing plus the new entrant's two hideaways");

        Hit(game, bear, game.Carol);
        game.Services.Triggers.PendingCount.Should().Be(3, "nothing is linked to the new incarnation yet");
        var script = game.Script(game.Alice);
        script.QueueFromRevealed((cards, _) => cards[0]);
        script.QueueFromRevealed((cards, _) => cards[0]);
        script.QueueMode(0);
        await game.ResolveAsync();
        first.Zone.Should().Be(ZoneType.Battlefield);
        AssertHidden(second, game.Alice, game.Players.Skip(1));
        bear.ExiledBy(bear.Ref).Should().HaveCount(2).And.NotContain(first).And.NotContain(second);
    }

    [Fact]
    public async Task ACopiedPermanentWithItsOwnHideawaysPlaysOnlyItsOwnCards()
    {
        using var game = Table(4, bob: new TestSeat(Deck: ["Hill Giant", "Plains", "Island", "Giant Growth", "Mountain", "Swamp"]));
        var (bear, first, second) = await EnterAndHide(game, First, Second);
        var bob = game.Bob;
        var bobScript = game.Script(bob);
        var giant = (Card)bob.Zones.Library.CardsView.Single(card => card.Name == "Hill Giant");
        var growth = (Card)bob.Zones.Library.CardsView.Single(card => card.Name == "Giant Growth");
        bobScript.QueueFromPile(bear);
        bobScript.QueueFromRevealed((cards, _) => cards.Single(card => card.InstanceId == giant.InstanceId));
        bobScript.QueueFromRevealed((cards, _) => cards.Single(card => card.InstanceId == growth.InstanceId));
        var clone = (Permanent)await game.EnterAsync(bob, "Clone");
        await game.ResolveAsync();

        var target = game.Place(game.Carol, "Ornithopter");
        game.Services.EventBus.Publish(new CombatDamageDealtEvent(clone, target, 6));
        game.Services.Triggers.PendingCount.Should().Be(0, "combat damage to a creature never qualifies");
        Hit(game, clone, game.Players[3]);
        game.Services.Triggers.PendingCount.Should().Be(1);
        bobScript.QueueMode(0);
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Battlefield);
        giant.Controller.Should().BeSameAs(bob);
        AssertHidden(growth, bob, game.Players.Where(seat => seat != bob));
        AssertHidden(first, game.Alice, game.Players.Skip(1));
        AssertHidden(second, game.Alice, game.Players.Skip(1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedForksBindExactSourceAndHiddenLinks(bool stacked)
    {
        using var game = Table(4);
        var (bear, first, second) = await EnterAndHide(game, First, Second);
        Hit(game, bear, game.Carol);
        SandboxGame? copy = null;
        if (stacked)
        {
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>();
                copy = Fork(game.Game);
                return PriorityAction.Pass;
            });
            game.Script(game.Alice).QueueMode(2);
            await game.ResolveAsync();
        }
        else copy = Fork(game.Game);

        copy.Should().NotBeNull();
        var child = Fork(copy!.Game);
        child.State.IsComplete.Should().BeTrue();
        var services = child.Game.Services;
        var firing = (TriggeredAbility)(stacked ? services.Stack.Top! : services.Triggers.WaitingOrDelayed.Single());
        firing.Source.Should().BeSameAs(child.State.CardMap[bear.InstanceId]);
        firing.SourceObject.Should().Be(bear.Ref);
        firing.Controller.Should().BeSameAs(child.Game.Players[0]);

        using (child.UncheckedDriver.Open()) await child.UncheckedDriver.PriorityRoundAsync();

        child.State.CardMap[first.InstanceId].Zone.Should().Be(ZoneType.Battlefield);
        AssertHidden((Card)child.State.CardMap[second.InstanceId], child.Game.Players[0], child.Game.Players.Skip(1));
        AssertHidden(first, game.Alice, game.Players.Skip(1));
        AssertHidden(second, game.Alice, game.Players.Skip(1));
        copy.Game.Services.Stack.Count.Should().Be(stacked ? 1 : 0);
        copy.Game.Services.Triggers.PendingCount.Should().Be(stacked ? 0 : 1);

        static SandboxGame Fork(Majik.Core.Game.Game source) =>
            SandboxGame.From(source.Players, new GameRandom(349265918), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueMode(0);
                return script;
            }, source.Services.Stack, source.Services.TurnState, source.Services.Cards);
    }

    [Fact]
    public async Task ReplayAtTheFourSeatPlayOfferPreservesTheUnplayedCardsPrivacy()
    {
        static LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(349265918));
            return LiveTable.Create(new Seat(Hand: [Ursine], Battlefield: ["Forest", "Forest", "Forest", "Forest", "Forest"],
                Library: Enumerable.Repeat(First, 12).ToArray(), Wastes: 0), new Seat(), new Seat(), new Seat());
        }

        var table = Position();
        using var facade = table.Facade;
        var bear = table.In(table.Alice, ZoneType.Hand, Ursine);
        table.KeepOpeningHands = true;
        var cast = false;
        GameSnapshot? save = null;
        string? state = null;
        Guid[]? hidden = null;
        var offers = 0;
        table.AttackAnswer = prompt => prompt.PlayerId == table.Alice.Id && cast
            && ((Permanent)bear).Zone == ZoneType.Battlefield && !((Permanent)bear).HasSummoningSickness
            ? new DeclareAttackersCommand([new(bear.InstanceId, table.Carol.Id)]) : null;
        table.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(ChooseModeCommand))
                || prompt.ModeOptions?.Any(option => option.Text == "Done") != true) return;
            offers++;
            prompt.PlayerId.Should().Be(table.Alice.Id);
            prompt.ModeOptions!.Select(option => option.Text).Should().Equal(First, First, "Done");
            hidden = table.Alice.Zones.Exile.GetCards().Select(card => card.InstanceId).ToArray();
            hidden.Should().HaveCount(2);
            AssertHiddenFromOpponents(facade, hidden);
            save = facade.SaveSnapshot();
            state = Fingerprint(facade);
        };

        await table.RunAsync(_ =>
        {
            if (cast || facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            cast = true;
            return LiveTable.Cast(bear);
        }, maxTurns: 5);
        table.Problems.Should().BeEmpty();
        offers.Should().Be(1);
        hidden.Should().NotBeNull();
        var remaining = hidden!.Single(id => table.Alice.Zones.Exile.CardsView.Any(card => card.InstanceId == id));
        AssertHiddenFromOpponents(facade, [remaining]);
        table.Alice.Zones.Battlefield.CardsView.Should().ContainSingle(card => card.Name == First);

        save.Should().NotBeNull();
        var serialized = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!;
        using var replay = await GameFacade.FromSnapshot(serialized, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Fingerprint(replay).Should().Be(state);
        AssertHiddenFromOpponents(replay, hidden);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await replay.SubmitAsync(new ChooseModeCommand(0) { PlayerId = replay.Alice.Id }).WaitAsync(HangGuard.Bound);
        var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        if (next.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
        {
            await replay.SubmitAsync(new ChooseManaCommand([]) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
            next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }
        next.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
        replay.LiveStack.Top.Should().BeOfType<Majik.Core.Spells.Spell>();
        replay.Alice.Zones.Exile.CardsView.Should().ContainSingle().Which.InstanceId.Should().Be(remaining);
        AssertHiddenFromOpponents(replay, [remaining]);

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

        static void AssertHiddenFromOpponents(GameFacade game, Guid[] cards)
        {
            foreach (var view in game.Seats.Skip(1).Select(seat => game.GetStateFor(seat.Id)))
            {
                var hiddenViews = view!.Players.Single(seat => seat.Id == game.Alice.Id).Exile.Cards;
                foreach (var id in cards) hiddenViews.Should().NotContain(card => card.InstanceId == id);
                hiddenViews.Where(card => card.IsFaceDown).Should().OnlyContain(card => card.Name != First && card.FaceDownCard == null);
            }
        }
    }

    private static TestGame Table(int seats, string first = First, string second = Second, TestSeat? bob = null)
    {
        var library = new TestSeat(Deck: [first, "Plains", "Island", second, "Mountain", "Swamp", "Forest", "Island"]);
        return seats == 4
            ? new TestGame(library, bob, carol: new TestSeat(), dave: new TestSeat())
            : new TestGame(library, bob);
    }

    private static async Task<(Permanent Source, Card First, Card Second)> EnterAndHide(
        TestGame game, string first, string second)
    {
        var library = game.Alice.Zones.Library.CardsView;
        var firstCard = (Card)library.Single(card => card.Name == first && (first != Land || card == library[0]));
        var secondCard = (Card)library.Single(card => card.Name == second);
        var script = game.Script(game.Alice);
        script.QueueFromRevealed((cards, _) => cards.Single(card => card.InstanceId == firstCard.InstanceId));
        script.QueueFromRevealed((cards, _) => cards.Single(card => card.InstanceId == secondCard.InstanceId));
        var source = (Permanent)await game.EnterAsync(game.Alice, Ursine);
        await game.ResolveAsync();
        source.ExiledBy(source.Ref).Should().Equal(firstCard, secondCard);
        AssertHidden(firstCard, game.Alice, game.Players.Skip(1));
        AssertHidden(secondCard, game.Alice, game.Players.Skip(1));
        return (source, firstCard, secondCard);
    }

    private static void Hit(TestGame game, Permanent source, Player target) =>
        game.Services.EventBus.Publish(new CombatDamageDealtEvent(source, target, 6));

    private static void AssertHidden(Card card, Player looker, IEnumerable<Player> otherSeats)
    {
        card.Zone.Should().Be(ZoneType.Exile);
        card.IsExiledFaceDown.Should().BeTrue();
        card.MayLookAtFaceDownExile(looker).Should().BeTrue();
        foreach (var seat in otherSeats) card.MayLookAtFaceDownExile(seat).Should().BeFalse();
    }
}
