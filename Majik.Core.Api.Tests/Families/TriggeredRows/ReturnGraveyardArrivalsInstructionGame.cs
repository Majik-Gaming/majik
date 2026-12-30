using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ReturnGraveyardArrivalsInstructionGame : TriggerInstructionGame
{
    internal const string Mandatory =
        "return to your hand all creature cards in your graveyard that were put there from the battlefield this turn";
    internal const string Optional =
        "you may return to your hand all creature cards that were put into your graveyard from the battlefield this turn";

    private readonly ConditionalWeakTable<TestGame, Scene> _cards = new();

    private sealed record Scene(Card Recent, Card Old, Card Opposing);

    internal override string Id => "return-graveyard-arrivals";
    internal override IReadOnlyList<string> Words => [Mandatory, Optional];

    // CR 109.5, 603.3a: the return reads its controller's graveyard and turn history. It needs no referent
    // or amount from the triggering event, so every event fixture can play it.
    internal override string? ExcludedByEvent(TriggerEventGame at, string head, string words) => null;

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is GraveyardDepartureEventGame ? "CR 603.2: taking a card out of the graveyard triggers it again." : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var recent = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var old = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var opposing = game.Place(Opponents(game, you)[0], "Goblin Piker", ZoneType.Graveyard);
        _cards.Add(game, new(recent, old, opposing));
        Mark();
        // For the product, load the same earlier moves when an event requires a full turn.
        // Moving these cards in setup would itself supply events to some of the heads under test.
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.Untap) Mark();
        });

        void Mark()
        {
            game.Services.TurnState.RecordGraveyardArrival(recent.Ref, ZoneType.Battlefield);
            game.Services.TurnState.RecordGraveyardArrival(opposing.Ref, ZoneType.Battlefield);
        }
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var (recent, old, opposing) = _cards.GetValue(game, _ => throw new InvalidOperationException("Missing return scene"));
        return times =>
        {
            Assert.Equal(times == 0 ? ZoneType.Graveyard : ZoneType.Hand, recent.Zone);
            Assert.Equal(ZoneType.Graveyard, old.Zone);
            Assert.Equal(ZoneType.Graveyard, opposing.Zone);
        };
    }
}
