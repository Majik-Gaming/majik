using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #3914 — turning a face-down permanent face up is a special action (CR 116.2b, 701.40b, 708.7), offered to its
/// controller as a legal action of its own (<see cref="LegalActionsDto.TurnFaceUpOptions"/>), answered with
/// <see cref="TurnFaceUpCommand"/>, and recorded and replayed as one. Client impact: it is no longer an
/// <see cref="AbilityRefDto"/> among the activatable abilities.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TurnFaceUpActionTests
{
    /// <summary>Alice has manifested the card named, from her library, before the game starts.</summary>
    private static (LiveTable Table, Permanent FaceDown) TableWithAManifest(string card, params string[] lands)
    {
        var table = LiveTable.Create(new Seat(Battlefield: lands, Library: [card]), new Seat());
        var faceDown = Manifest(table, card);
        return (table, faceDown);
    }

    internal static Permanent Manifest(LiveTable table, string card)
    {
        var game = table.Facade;
        using var scope = game.Game.EnterScope();
        using var seats = GameRegistries.InstallSeatLookups();
        Majik.Core.Game.Game.RegisterSeatServices(game.Game.Players, game.Services.EventBus, game.Services.Zones,
            game.Services.Effects, game.Services.Triggers);
        var top = table.Alice.Zones.Library.GetCards().First(c => c.Name == card);
        table.Alice.Zones.Library.RemoveCard(top);
        return ManifestEffect.ManifestCard(table.Alice, top, game.Services.Zones);
    }

    private static bool AlicesFirstMain(LiveTable t, PromptDto p) =>
        p.PlayerId == t.Alice.Id && t.AliceTurn && t.IsMain && t.StackCount == 0
        && p.ExpectedKinds.Contains(nameof(PassPriorityCommand));

    [Fact]
    public async Task ItIsOfferedAsAnActionOfItsOwn_TakenAtOnce_AndPriorityComesBackToThePlayer()
    {
        var (t, faceDown) = TableWithAManifest("Grizzly Bears", "Forest", "Forest");
        var bears = (Permanent)SeatCardView.RepresentedCard(faceDown);
        PromptDto? offeredAt = null, next = null;
        TurnFaceUpOptionDto? option = null;
        List<PromptDto> bobsPrompts = [];
        var onStack = 0;
        t.Facade.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.StackObjectAddedEvent>(_ => onStack++);

        await t.RunAsync(p =>
        {
            if (!AlicesFirstMain(t, p)) return null;
            if (option is null)
            {
                offeredAt = p;
                option = p.LegalActions!.TurnFaceUpOptions!.Single();
                return new TurnFaceUpCommand(option.PermanentInstanceId, option.Id);
            }
            next ??= p;
            return null;
        }, bob: p => { bobsPrompts.Add(p); return null; });

        t.Problems.Should().BeEmpty();
        option.Should().NotBeNull();
        option!.PermanentInstanceId.Should().Be(faceDown.InstanceId);
        option.ManaCost.Should().Be("{1}{G}");
        option.Label.Should().Be("Turn face up");
        offeredAt!.ExpectedKinds.Should().Contain(nameof(TurnFaceUpCommand));
        offeredAt.LegalActions!.ActivatableAbilities.Should().NotContain(a => a.PermanentInstanceId == faceDown.InstanceId,
            "CR 116.2b — it is no ability of the permanent");

        // Face up at once, with nothing on the stack, and the same player has priority again to act on it.
        onStack.Should().Be(0, "a special action uses no stack");
        bears.IsFaceDown.Should().BeFalse();
        next.Should().NotBeNull("the player who took the special action receives priority (CR 117.3c)");
        next!.PlayerId.Should().Be(t.Alice.Id);
        next.LegalActions!.TurnFaceUpOptions.Should().BeNullOrEmpty("it is face up now");
        t.Alice.Zones.Battlefield.GetCards().Should().Contain(bears);

        // Nobody else was ever offered it, or told of what it is.
        bobsPrompts.Select(p => p.LegalActions?.TurnFaceUpOptions).Should().OnlyContain(o => o == null || o.Count == 0);
        t.Facade.Log.Actions.Select(a => a.Command).OfType<TurnFaceUpCommand>().Should().ContainSingle();
        t.Facade.Log.Actions.Single(a => a.Command is TurnFaceUpCommand).OfferedChoice
            .Should().BeEquivalentTo(new ReplayOffer("TurnFaceUp", null, "{1}{G}"));
    }

    [Fact]
    public async Task CancellingThePaymentKeepsPriorityAndRevealsNothing()
    {
        var (t, hidden) = TableWithAManifest("Grizzly Bears", "Forest", "Forest");
        var turned = 0;
        t.Facade.EventBus.Subscribe<Events.PermanentTurnedFaceUp>(_ => turned++);
        var cancelled = false;
        var retried = false;
        var submitted = false;
        t.CancelAt = p =>
        {
            if (!submitted || cancelled || p.ManaPayment is null) return false;
            cancelled = true;
            return true;
        };
        await t.RunAsync(p =>
        {
            if (!AlicesFirstMain(t, p) || retried) return null;
            if (submitted)
            {
                cancelled.Should().BeTrue();
                hidden.IsFaceDown.Should().BeTrue();
                turned.Should().Be(0);
                t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(c => !c.IsTapped);
                retried = true;
            }
            submitted = true;
            return t.TurnFaceUp(hidden);
        }, bob: p =>
        {
            if (cancelled && !retried) throw new InvalidOperationException("Bob got priority after Alice cancelled.");
            return null;
        });
        t.Problems.Should().BeEmpty();
        retried.Should().BeTrue();
        turned.Should().Be(1);
    }

    [Fact]
    public async Task ASecondOrForgedCommand_IsRefused_AndSpendsNothing()
    {
        var (t, faceDown) = TableWithAManifest("Grizzly Bears", "Forest", "Forest", "Forest", "Forest");
        TurnFaceUpOptionDto? option = null;
        var phase = 0;
        await t.RunAsync(p =>
        {
            if (!AlicesFirstMain(t, p)) return null;
            switch (phase++)
            {
                case 0:
                    option = p.LegalActions!.TurnFaceUpOptions!.Single();
                    return new TurnFaceUpCommand(option.PermanentInstanceId, option.Id);
                case 1: // the offer is stale: the permanent is face up
                    return new TurnFaceUpCommand(option!.PermanentInstanceId, option.Id);
                case 2: // an option that was never offered
                    return new TurnFaceUpCommand(SeatCardView.RepresentedCard(faceDown).InstanceId, "forged");
                default:
                    return null;
            }
        });

        t.Problems.Should().HaveCount(2).And.OnlyContain(m => m.StartsWith("TurnFaceUpCommand rejected"),
            "the two refusals are the only things that went wrong");
        t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(c => c.IsTapped).Should().Be(2, "only the one payment was made");
    }

    [Fact]
    public async Task ADirectAgentIsToldWhyItsUnavailableAndStaleChoicesAreRefused()
    {
        var (t, faceDown) = TableWithAManifest("Grizzly Bears", "Forest", "Forest", "Forest", "Forest");
        var agent = new ScriptedAgent { PlainAnswers = true };
        t.Facade.ReplaceAgent(t.Alice.Id, agent);
        PriorityAction.TurnFaceUp? offer = null;
        var turned = 0;
        t.Facade.EventBus.Subscribe<Events.PermanentTurnedFaceUp>(_ => turned++);

        agent.QueuePriorityAt(StepStateType.Upkeep, _ => new PriorityAction.TurnFaceUp(faceDown, "{0}"));
        agent.QueuePriorityAt(StepStateType.PreCombatMain, ctx =>
        {
            faceDown.IsFaceDown.Should().BeTrue();
            t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(c => !c.IsTapped);
            return offer = OfferedPriorityActions.For(ctx).OfType<PriorityAction.TurnFaceUp>().Single();
        });
        agent.QueuePriorityAt(StepStateType.PreCombatMain, _ => offer!);

        await t.RunAsync(_ => null);

        t.Problems.Should().BeEmpty();
        turned.Should().Be(1);
        agent.ActionsReversed.Should().HaveCount(2)
            .And.OnlyContain(reason => reason.Contains("turn face up") && reason.Contains("no longer available"));
        agent.PaymentsAsked.Should().ContainSingle();
        t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(c => c.IsTapped).Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManaPaymentMustLeaveThePermanentOnTheBattlefield(bool hasAnotherCreature)
    {
        var (t, faceDown) = TableWithAManifest("Gifted Aetherborn",
            hasAnotherCreature ? ["Phyrexian Tower", "Savannah Lions"] : ["Phyrexian Tower"]);
        var tower = t.In(t.Alice, ZoneType.Battlefield, "Phyrexian Tower");
        t.ManaAnswer = _ => new ChooseManaCommand([tower.InstanceId]);
        t.PreferTargets.Add(faceDown.InstanceId);
        var checkedOffer = false;
        await t.RunAsync(p =>
        {
            if (checkedOffer || !AlicesFirstMain(t, p)) return null;
            checkedOffer = true;
            var options = p.LegalActions!.TurnFaceUpOptions ?? [];
            options.Should().HaveCount(hasAnotherCreature ? 1 : 0);
            return hasAnotherCreature ? t.TurnFaceUp(faceDown) : null;
        });

        t.Problems.Should().BeEmpty();
        checkedOffer.Should().BeTrue();
        if (hasAnotherCreature)
        {
            SeatCardView.RepresentedCard(faceDown).Zone.Should().Be(ZoneType.Battlefield);
            SeatCardView.RepresentedCard(faceDown).As<Permanent>().IsFaceDown.Should().BeFalse();
            t.Alice.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.Name == "Savannah Lions");
        }
        else
        {
            faceDown.Zone.Should().Be(ZoneType.Battlefield);
            faceDown.IsFaceDown.Should().BeTrue();
            tower.As<Permanent>().IsTapped.Should().BeFalse();
        }
    }

    [Fact]
    public async Task ACardThatIsNoCreatureCard_OffersNothing()
    {
        var (t, _) = TableWithAManifest("Forest", "Forest", "Forest");
        var offers = new List<LegalActionsDto?>();
        await t.RunAsync(p =>
        {
            if (AlicesFirstMain(t, p)) offers.Add(p.LegalActions);
            return null;
        });

        offers.Should().NotBeEmpty();
        offers.Should().OnlyContain(o => o!.TurnFaceUpOptions == null || o.TurnFaceUpOptions.Count == 0);
    }

    [Fact]
    public async Task ItIsOfferedOnAnOpponentsTurn_WhenItsControllerHasPriority()
    {
        var (t, faceDown) = TableWithAManifest("Grizzly Bears", "Forest", "Forest");
        var offeredOnBobsTurn = false;
        await t.RunAsync(
            alice: p =>
            {
                if (p.PlayerId == t.Alice.Id && !t.AliceTurn && p.LegalActions?.TurnFaceUpOptions is { Count: 1 } options)
                {
                    offeredOnBobsTurn = true;
                    return new TurnFaceUpCommand(options[0].PermanentInstanceId, options[0].Id);
                }
                return null;
            },
            maxTurns: 2);

        t.Problems.Should().BeEmpty();
        offeredOnBobsTurn.Should().BeTrue("CR 116.2b — any time the player has priority, not at sorcery speed");
        SeatCardView.RepresentedCard(faceDown).As<Permanent>().IsFaceDown.Should().BeFalse();
    }

    // ── Replay and bots ─────────────────────────────────────────────────

    [Fact]
    public async Task ASavedGame_ReplaysTheTurnUp_ByItsOfferedWay()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Reality Shift"], Battlefield: ["Island", "Island", "Forest", "Forest", "Innocuous Rat"],
                Library: Enumerable.Repeat("Grizzly Bears", 12).ToArray(), Wastes: 0), new Seat());
        var t = Position();
        GameSnapshot? saved = null;
        await t.RunAsync(t.InMain(
            () =>
            {
                t.PreferTargets.Insert(0, t.In(t.Alice, ZoneType.Battlefield, "Innocuous Rat").InstanceId);
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Reality Shift"));
            },
            () => t.TurnFaceUp(t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsFaceDown)),
            () => { saved = t.Facade.SaveSnapshot(); return null; }));
        t.Problems.Should().BeEmpty();
        var logged = t.Facade.Log.Actions.Single(a => a.Command is TurnFaceUpCommand);

        // The log keeps the way it was offered, not the id of the offer, which is new on every prompt.
        JsonSerializer.Serialize<GameCommand>(logged.Command).Should().Contain("turnFaceUp");
        logged.OfferedChoice.Should().NotBeNull();
        logged.OfferedChoice!.Kind.Should().Be("TurnFaceUp");
        logged.OfferedChoice.Cost.Should().Be("{1}{G}");
        JsonSerializer.Deserialize<GameCommand>(JsonSerializer.Serialize<GameCommand>(logged.Command))
            .Should().BeOfType<TurnFaceUpCommand>();

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var log = snapshot.Log.Select(a => a.Command is TurnFaceUpCommand up
            ? a with { Command = up with { OptionId = "expired" } } : a).ToArray();
        using var restored = await GameFacade.FromSnapshot(snapshot with { Log = log }, () => Position().Facade)
            .WaitAsync(HangGuard.Bound);
        restored.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsFaceDown).Should().BeEmpty();
        restored.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Grizzly Bears").Should().Be(1);
    }

    [Fact]
    public void ABotDecisionToTurnItUp_IsRecordedAndDecodedOnTheSameOffer()
    {
        using var game = new Majik.TestSupport.TestGame();
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        Permanent faceDown;
        using (game.Game.EnterScope()) faceDown = ManifestEffect.Resolve(game.Alice, game.Services.Zones)!;
        game.AddMana(game.Alice, "1G");
        var context = game.Context();
        PriorityKinds.Build(context).Should().Contain(typeof(TurnFaceUpCommand));
        PriorityKinds.Build(game.Context(game.Bob)).Should().NotContain(typeof(TurnFaceUpCommand));

        var offered = OfferedPriorityActions.For(context).OfType<PriorityAction.TurnFaceUp>().Should().ContainSingle().Which;
        var payload = BotDecisionCodec.EncodePriority(offered);
        var decoded = BotDecisionCodec.DecodePriority(
            JsonSerializer.Deserialize<BotDecisionPayload>(JsonSerializer.Serialize(payload))!, context, game.Alice);

        payload.Should().BeOfType<TurnFaceUpPayload>().Which.PermanentId.Should().Be(faceDown.InstanceId);
        decoded.Should().BeOfType<PriorityAction.TurnFaceUp>().Which.Should().Be(offered);
        var onlyRoute = BotDecisionCodec.EncodePriority(new PriorityAction.TurnFaceUp(faceDown));
        BotDecisionCodec.DecodePriority(onlyRoute, context, game.Alice).Should().Be(offered);
    }
}
