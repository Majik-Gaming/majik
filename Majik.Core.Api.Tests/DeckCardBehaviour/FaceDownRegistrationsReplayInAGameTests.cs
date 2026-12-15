using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Cards;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #6082, CR 708.2a, 708.8 — a printed rule a permanent makes exists only while it is face up, through the
/// facade and a save: a Drannith Magistrate manifested (Reality Shift) from the library restricts nobody while face down and
/// restricts its controller's opponents once it is turned up, in the game as it is played and in the game
/// rebuilt from a snapshot saved at each point (the snapshot is the command log, so the rebuilt game turns it
/// down and up again).
/// </summary>
[Trait("Category", "Guard")]
public sealed class FaceDownRegistrationsReplayInAGameTests
{
    private static LiveTable Position() =>
        // Alice's library is twelve Magistrates and nothing else, so whichever the opening draw leaves on top is the one
        // manifested, in the game as played and in the game rebuilt from a save.
        LiveTable.Create(
            new Seat(Hand: ["Reality Shift"], Battlefield: ["Island", "Island", "Plains", "Plains", "Plains", "Plains", "Innocuous Rat"], Library: Enumerable.Repeat("Drannith Magistrate", 12).ToArray(), Wastes: 0),
            new Seat());

    private static bool BobMustCastFromHand(GameFacade facade)
    {
        using (facade.Game.EnterScope()) return CastingRestrictions.MustCastFromHand(facade.Bob);
    }

    private static bool IsFaceDown(GameFacade facade) =>
        facade.Alice.Zones.Battlefield.GetCards().OfType<ManifestedCreature>().Any();

    [Fact]
    public async Task AFaceDownMagistrate_RestrictsNobody_AndTurnedUp_RestrictsBob_AlsoInTheGameRebuiltFromASave()
    {
        var t = Position();
        using var facade = t.Facade;
        GameSnapshot? down = null, up = null;
        bool? restrictedDown = null, restrictedUp = null;

        await t.RunAsync(t.InMain(
            () =>
            {
                t.PreferTargets.Insert(0, t.In(t.Alice, Zones.ZoneType.Battlefield, "Innocuous Rat").InstanceId);
                return LiveTable.Cast(t.In(t.Alice, Zones.ZoneType.Hand, "Reality Shift"));
            },
            () =>
            {
                IsFaceDown(facade).Should().BeTrue("Reality Shift exiled the Rat and manifested the top card");
                restrictedDown = BobMustCastFromHand(facade);
                down = facade.SaveSnapshot();
                var faceDown = facade.Alice.Zones.Battlefield.GetCards().OfType<ManifestedCreature>().Single();
                Console.WriteLine("DIAG " + faceDown.UnderlyingCard.Name + " " + faceDown.UnderlyingCard.GetType().Name + " zone " + faceDown.UnderlyingCard.Zone + " abilities: " + string.Join(",", faceDown.Abilities.Select(a => a.GetType().Name)) + " eff: " + string.Join(",", faceDown.EffectiveAbilities.Select(a => a.GetType().Name)));
                return new ActivateAbilityCommand(faceDown.InstanceId, faceDown.EffectiveAbilities.OfType<FaceDownActivatedAbility>().Single().Id);
            },
            () =>
            {
                IsFaceDown(facade).Should().BeFalse("turned face up");
                restrictedUp = BobMustCastFromHand(facade);
                up = facade.SaveSnapshot();
                return null;
            }));

        t.Problems.Should().BeEmpty();
        restrictedDown.Should().BeFalse("a face-down permanent has no abilities (CR 708.2a)");
        restrictedUp.Should().BeTrue("turned face up it is Drannith Magistrate (CR 708.8)");

        using var rebuiltDown = await GameFacade.FromSnapshot(Roundtrip(down!), () => Position().Facade).WaitAsync(HangGuard.Bound);
        IsFaceDown(rebuiltDown).Should().BeTrue();
        BobMustCastFromHand(rebuiltDown).Should().BeFalse("the game rebuilt while it is face down holds nothing of the print");

        using var rebuiltUp = await GameFacade.FromSnapshot(Roundtrip(up!), () => Position().Facade).WaitAsync(HangGuard.Bound);
        IsFaceDown(rebuiltUp).Should().BeFalse();
        BobMustCastFromHand(rebuiltUp).Should().BeTrue("the game rebuilt after it was turned face up restricts Bob once");
    }

    private static GameSnapshot Roundtrip(GameSnapshot snapshot) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
}
