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
using Majik.Core.Zones;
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
    private static (LiveTable Table, ManifestedCreature FaceDown) TableWithAManifest(string card, params string[] lands)
    {
        var table = LiveTable.Create(new Seat(Battlefield: lands, Library: [card]), new Seat());
        var faceDown = Manifest(table, card);
        return (table, faceDown);
    }

    private static ManifestedCreature Manifest(LiveTable table, string card)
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
        var bears = (Permanent)faceDown.UnderlyingCard;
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
                    return new TurnFaceUpCommand(faceDown.UnderlyingCard.InstanceId, "forged");
                default:
                    return null;
            }
        });

        t.Problems.Should().HaveCount(2).And.OnlyContain(m => m.StartsWith("TurnFaceUpCommand rejected"),
            "the two refusals are the only things that went wrong");
        t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(c => c.IsTapped).Should().Be(2, "only the one payment was made");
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
        faceDown.UnderlyingCard.As<Permanent>().IsFaceDown.Should().BeFalse();
    }

    // ── Replay and bots ─────────────────────────────────────────────────

    [Fact]
    public async Task ASavedGame_ReplaysTheTurnUp_ByItsOfferedWay()
    {
        var (t, _) = TableWithAManifest("Grizzly Bears", "Forest", "Forest");
        var done = false;
        await t.RunAsync(p =>
        {
            if (!AlicesFirstMain(t, p)) return null;
            if (done) return null;
            done = true;
            var option = p.LegalActions!.TurnFaceUpOptions!.Single();
            return new TurnFaceUpCommand(option.PermanentInstanceId, option.Id);
        });
        t.Problems.Should().BeEmpty();
        var logged = t.Facade.Log.Actions.Single(a => a.Command is TurnFaceUpCommand);

        // The log keeps the way it was offered, not the id of the offer, which is new on every prompt.
        JsonSerializer.Serialize<GameCommand>(logged.Command).Should().Contain("turnFaceUp");
        logged.OfferedChoice.Should().NotBeNull();
        logged.OfferedChoice!.Kind.Should().Be("TurnFaceUp");
        logged.OfferedChoice.Cost.Should().Be("{1}{G}");
        JsonSerializer.Deserialize<GameCommand>(JsonSerializer.Serialize<GameCommand>(logged.Command))
            .Should().BeOfType<TurnFaceUpCommand>();
    }

    [Fact]
    public void ABotDecisionToTurnItUp_IsRecordedAndDecodedOnTheSameOffer()
    {
        using var game = new Majik.TestSupport.TestGame();
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        ManifestedCreature faceDown;
        using (game.Game.EnterScope()) faceDown = ManifestEffect.Resolve(game.Alice, game.Services.Zones)!;
        game.AddMana(game.Alice, "1G");
        var context = game.Context();

        var offered = OfferedPriorityActions.For(context).OfType<PriorityAction.TurnFaceUp>().Should().ContainSingle().Which;
        var payload = BotDecisionCodec.EncodePriority(offered);
        var decoded = BotDecisionCodec.DecodePriority(
            JsonSerializer.Deserialize<BotDecisionPayload>(JsonSerializer.Serialize(payload))!, context, game.Alice);

        payload.Should().BeOfType<TurnFaceUpPayload>().Which.PermanentId.Should().Be(faceDown.InstanceId);
        decoded.Should().BeOfType<PriorityAction.TurnFaceUp>().Which.Should().Be(offered);
    }
}
