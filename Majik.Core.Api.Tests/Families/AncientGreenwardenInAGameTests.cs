using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Ancient Greenwarden as printed: its reach, its land plays from the graveyard and its extra triggers together.</summary>
public sealed class AncientGreenwardenInAGameTests
{
    internal const string Greenwarden = "Ancient Greenwarden";
    private const string Fountain = "Radiant Fountain";
    private const string Geopede = "Tunneling Geopede";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Greenwarden, 1), Validates(Greenwarden, 2), Validates(Greenwarden, 3)]
    public async Task ItIsCastPlaysAGraveyardLandForTwoTriggersAndBlocksAFlyer(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        await PlayEveryLine();
    }

    internal static async Task PlayEveryLine()
    {
        using var game = Table.New();
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, Greenwarden, ZoneType.Hand);
        game.AddMana(game.Alice, "3GG");
        Assert.False(await game.CastAsync(game.Alice, card));
        game.AddMana(game.Alice, "1");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        var warden = Assert.IsType<Creature>(card);
        Assert.Equal(ZoneType.Battlefield, warden.Zone);
        Assert.Equal((5, 7), (warden.GetEffectivePower(), warden.GetEffectiveToughness()));

        var land = game.Place(game.Alice, Fountain, ZoneType.Graveyard);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Equal(24, game.Alice.LifeTotal);

        var drake = (Creature)game.Place(game.Bob, "Wind Drake");
        game.Place(game.Bob, "Forest", ZoneType.Library);
        var combat = await CombatKeywordLinesInAGameTests.Fight(game, game.Bob, [drake], (warden, drake));
        Assert.Empty(combat.Refused);
        Assert.Equal(ZoneType.Graveyard, drake.Zone);
        Assert.Equal(24, game.Alice.LifeTotal);
    }

    // CR 305.2, 305.3, 603.2d. A trigger of the land itself, not only landfall, triggers once more.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandPlayedFromTheGraveyardUsesTheTurnsPlayAndTriggersTwice(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, Greenwarden);
        game.Place(game.Alice, Geopede);
        var land = game.Place(game.Alice, Fountain, ZoneType.Graveyard);
        var second = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        var hand = game.Place(game.Alice, "Island", ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Swamp", ZoneType.Graveyard);
        game.SetTurn(game.Bob);
        Assert.DoesNotContain(land.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        Assert.DoesNotContain(theirs.InstanceId, Legal(game, game.Bob).PlayableLandIds);
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));

        game.SetTurn(game.Alice);
        Assert.DoesNotContain(theirs.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
        await game.ResolveAsync();
        Assert.Equal(24, game.Alice.LifeTotal);
        Assert.All(game.Players.Where(player => player != game.Alice), player => Assert.Equal(18, player.LifeTotal));
        Assert.Empty(Legal(game, game.Alice).PlayableLandIds);
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(second)));
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(hand)));
    }

    // CR 712.9. Only the land face of a modal card is covered, and it is a land that enters.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLandOnTheBackOfAModalCardIsPlayedAndTriggersTwice(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, Greenwarden);
        game.Place(game.Alice, Geopede);
        var card = game.Place(game.Alice, "Kazandu Mammoth", ZoneType.Graveyard);
        game.AddMana(game.Alice, "1GG");
        var option = Assert.Single(PriorityLegalActions.BuildWithOptions(game.Context(game.Alice)).CastOptions,
            option => option.Card == card);
        Assert.True(option.BackFace);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []) { MdfcBackFace = true }));
        await game.ResolveAsync();
        Assert.Single(game.Alice.Zones.Battlefield.CardsView, current => current.Name == "Kazandu Valley");
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    // CR 603.2d. The land's controller does not matter; the controller of the permanent that triggers does.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnyPlayersLandCountsButOnlyForYourPermanents(int seats)
    {
        using var game = Seats(seats);
        var last = game.Players[^1];
        var warden = (Permanent)game.Place(game.Alice, Greenwarden);
        game.Place(game.Alice, "Sarinth Greatwurm");
        game.Place(last, "Sarinth Greatwurm");
        game.Enter(last, "Forest");
        await game.ResolveAsync();
        Assert.Equal((2, 1), (Stones(game.Alice), Stones(last)));

        game.Enter(last, Fountain);
        await game.ResolveAsync();
        Assert.Equal((4, 2), (Stones(game.Alice), Stones(last)));
        Assert.Equal(22, last.LifeTotal);

        // A creature is no cause, and a graveyard card that triggers is no permanent.
        game.Place(game.Alice, "Soul Warden");
        var ghast = game.Place(game.Alice, "Bloodghast", ZoneType.Graveyard);
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(false);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Enter(last, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);
        game.Enter(game.Alice, "Forest");
        Assert.Single(fired, e => ReferenceEquals(e.Ability.Source, ghast));
        await game.ResolveAsync();
        Assert.Equal((6, 3), (Stones(game.Alice), Stones(last)));

        warden.ChangeController(last);
        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Equal((7, 5), (Stones(game.Alice), Stones(last)));

        static int Stones(Player player) =>
            player.Zones.Battlefield.CardsView.Count(card => CurrentCharacteristics.HasSubtype(card, CardSubtype.Powerstone));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoOfThemAddTwoFiringsButGiveNoSecondLandPlay(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, Greenwarden);
        game.Place(game.Alice, Greenwarden);
        game.Place(game.Alice, Geopede);
        var land = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        var other = game.Place(game.Alice, "Island", ZoneType.Graveyard);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
        await game.ResolveAsync();
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(other)));
    }

    // CR 603.6a, 603.10. An entry is judged on the board after the event.
    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task ItCountsForALandThatEntersWithItAndNotForOneThatEntersAsItLeaves(bool enters, int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, Geopede);
        var warden = game.Place(game.Alice, Greenwarden, enters ? ZoneType.Hand : ZoneType.Battlefield);
        var land = game.Place(game.Alice, Fountain, ZoneType.Hand);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([
                new ZoneMove(warden, enters ? ZoneType.Battlefield : ZoneType.Graveyard, game.Alice),
                new ZoneMove(land, ZoneType.Battlefield, game.Alice)]);
        await game.ResolveAsync();
        Assert.Equal(enters ? ZoneType.Battlefield : ZoneType.Graveyard, warden.Zone);
        Assert.Equal(enters ? (24, 18) : (22, 19), (game.Alice.LifeTotal, game.Bob.LifeTotal));
    }

    // CR 613.1f.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WithoutItsAbilitiesItGivesNeitherThePlayNorTheTrigger(int seats)
    {
        using var game = Seats(seats);
        var warden = (Permanent)game.Place(game.Alice, Greenwarden);
        game.Place(game.Alice, Geopede);
        var land = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        Assert.Contains(land.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(warden));

        Assert.DoesNotContain(land.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
        game.Enter(game.Alice, "Island");
        await game.ResolveAsync();
        Assert.Equal(19, game.Bob.LifeTotal);
    }

    // CR 702.26b.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItGivesNeitherThePlayNorTheTriggerWhileItIsPhasedOut(int seats)
    {
        using var game = Seats(seats);
        var warden = (Permanent)game.Place(game.Alice, Greenwarden);
        game.Place(game.Alice, Geopede);
        var land = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        warden.SetPhasedStatus(new(game.Alice.Id));
        Assert.DoesNotContain(land.InstanceId, Legal(game, game.Alice).PlayableLandIds);
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
        game.Enter(game.Alice, "Island");
        await game.ResolveAsync();
        Assert.Equal(19, game.Bob.LifeTotal);

        warden.SetPhasedStatus(null);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
        await game.ResolveAsync();
        Assert.Equal(17, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACompleteGamePlaysTheGraveyardLandForTwoTriggers(int seats)
    {
        var opponent = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 7)]);
        using var game = new TestGame(alice: new(Deck: [.. Enumerable.Repeat("Ornithopter", 8)]), bob: opponent,
            carol: seats == 4 ? opponent : null, dave: seats == 4 ? opponent : null);
        game.Place(game.Alice, Greenwarden);
        var land = game.Place(game.Alice, Fountain, ZoneType.Graveyard);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.PlayLand(land));

        await game.PlayFromStartAsync(game.Alice, turns: 1).WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Equal(2, fired.Count(e => ReferenceEquals(e.Ability.Source, land)));
        Assert.Equal(24, game.Alice.LifeTotal);
    }

    private static TestGame Seats(int seats) =>
        seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static Majik.Core.Api.Dtos.LegalActionsDto Legal(TestGame game, Player player) =>
        PriorityLegalActions.Build(game.Context(player));
}
