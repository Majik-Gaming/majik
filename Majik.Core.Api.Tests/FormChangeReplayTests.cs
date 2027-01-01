using Majik.Core.Abilities;
using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.IndependentReprove;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class FormChangeReplayTests
{
    // CR 603.3, 608.2h. Rebuild both while the triggering spell and its trigger wait and once the trigger has resolved.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ReplayKeepsTheSpellAndTheCurrentForm(int depth)
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Forest", "Forest"]), new Seat(Battlefield: ["Opal Titan"]));
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(77));
        var table = Position();
        using var facade = table.Facade;
        var bear = table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        table.KeepOpeningHands = true;
        GameSnapshot? snapshot = null;
        table.Observe = prompt =>
        {
            if (snapshot is null && facade.LiveStack.Count == depth && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                snapshot = facade.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(bear)), maxTurns: 1);
        Assert.Empty(table.Problems);
        Assert.NotNull(snapshot);

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(77));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(depth, restored.LiveStack.Count);
        var titan = (Permanent)restored.Bob.Zones.Battlefield.CardsView.Single(c => c.Name == "Opal Titan");
        Assert.Equal(depth == 1, titan.IsEffectivelyCreature());
        Assert.Equal(depth == 1, Protection.HasProtectionFromColor(titan, ManaColor.Green));
    }

    // CR 734.1. An illegal attempt to cast the last card leaves no empty-hand trigger behind.
    [Fact]
    public async Task ReversingTheCastAlsoReversesTheEmptyHandTrigger()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var spell = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        var card = (Permanent)game.Place(game.Alice, "Veiled Crocodile");
        game.SetTurn(game.Bob);
        Assert.False(await game.CastAsync(game.Bob, spell));
        Assert.Equal(ZoneType.Hand, spell.Zone);
        await game.ResolveAsync();
        Assert.False(card.IsEffectivelyCreature());
    }

    // CR 305.1, 305.4. The event follows the player, including when a permission lets them play another player's card.
    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Library)]
    [InlineData(ZoneType.Graveyard)]
    public async Task ALandPlayedOutsideTheHandStillWakesTheHerd(ZoneType zone)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var herd = (Permanent)game.Place(game.Alice, "Hidden Herd");
        if (zone != ZoneType.Exile)
            game.Place(game.Bob, zone == ZoneType.Library ? "Oracle of Mul Daya" : "Crucible of Worlds");
        var land = game.Place(zone == ZoneType.Exile ? game.Alice : game.Bob, "City of Traitors", zone);
        if (zone == ZoneType.Exile) land.GrantRuntimeExileLandPlay(game.Bob);
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.PlayLand(land)));
        await game.ResolveAsync();
        Assert.True(herd.IsEffectivelyCreature());
    }

    // CR 708.2, 608.2h. A face-down spell wakes the Titan but reveals no color through protection.
    [Fact]
    public async Task TheTitanSeesOnlyTheFaceDownSpell()
    {
        const string commander = "Isamaru, Hound of Konda";
        using var table = WireTable.Commander(
            new WireSeat(commander, Hand: ["Canyon Lurkers", "Grizzly Bears"], Battlefield: ["Wastes", "Wastes", "Wastes"]),
            new WireSeat(commander, Battlefield: ["Opal Titan"]));
        var hand = table.Facade.Seats[0].Zones.Hand.GetCards();
        var bear = (Permanent)hand.Single(c => c.Name == "Grizzly Bears");
        // Borrow the cost as in FaceDownCastInAGameTests. The source of that cost stays refused.
        var morph = hand.Single(c => c.Name == "Canyon Lurkers").Abilities.OfType<FaceDownCastAbility>().Single();
        bear.AddAbility(morph.Definition.CreateAbility(bear, bear.Owner!));
        var titan = (Permanent)table.Facade.Seats[1].Zones.Battlefield.CardsView.Single(c => c.Name == "Opal Titan");
        var cast = false;
        table.Act = (seat, prompt) =>
        {
            if (seat != 0 || cast || table.Facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            var option = prompt.LegalActions!.CastOptions!.Single(o => o.CardInstanceId == bear.InstanceId && o.Kind == "Morph");
            cast = true;
            return new CastSpellCommand(bear.InstanceId, [], null, null, CastOptionId: option.Id);
        };
        await table.RunAsync(1);
        Assert.Empty(table.Problems);
        Assert.True(cast);
        Assert.True(titan.IsEffectivelyCreature());
        Assert.False(Protection.HasProtectionFromColor(titan, ManaColor.Green));
    }
}
