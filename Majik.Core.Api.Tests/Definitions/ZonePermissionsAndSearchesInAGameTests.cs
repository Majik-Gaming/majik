using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed class ZonePermissionsAndSearchesInAGameTests
{
    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    public async Task Channeler_PlaysAtMostOneOfTheExiledCardsAndThePermissionExpires(int seats, int librarySize)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Magmatic Channeler");
        source.ClearSummoningSickness();
        var payment = game.Place(game.Alice, "Shock", ZoneType.Hand);
        foreach (var name in new[] { "Lightning Bolt", "Counterspell", "Wrath of God", "Island" })
            game.Place(game.Alice, name, ZoneType.Graveyard);
        var cards = Enumerable.Range(0, librarySize).Select(i =>
            game.Place(game.Alice, i == 0 ? "Grizzly Bears" : "Forest", ZoneType.Library)).ToArray();
        var chosen = cards.LastOrDefault();
        if (chosen is not null) game.Script(game.Alice).QueueLibraryPick(options => options.Single(card => card == chosen));
        source.GetEffectivePower().Should().Be(1);
        source.GetEffectiveToughness().Should().Be(3);

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        payment.Zone.Should().Be(ZoneType.Graveyard);
        source.IsTapped.Should().BeTrue();
        source.GetEffectivePower().Should().Be(4);
        source.GetEffectiveToughness().Should().Be(4);
        cards.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
        if (chosen is null) return;
        if (librarySize == 1) chosen.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
        else
        {
            chosen.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(game.Alice);
            cards[0].RuntimeExileCastAllowedCaster.Should().BeNull();
        }
        await game.BeginStepAsync(StepStateType.Cleanup);
        chosen.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        chosen.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    [Fact]
    [ProvesFamily("line.simple-activation", Scenario.Replacement, Partition = "exile-top-choose-play")]
    public async Task Channeler_OnlyOffersCardsActuallyExiled()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Magmatic Channeler");
        source.ClearSummoningSickness();
        game.Place(game.Alice, "Shock", ZoneType.Hand);
        var redirected = game.Place(game.Alice, "Forest", ZoneType.Library);
        var eligible = game.Place(game.Alice, "Mountain", ZoneType.Library);
        game.Services.Replacements.Register(new KeepOutOfExile(redirected));
        game.Script(game.Alice).QueueLibraryPick(options => options.Should().ContainSingle().Which);

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        redirected.Zone.Should().Be(ZoneType.Graveyard);
        redirected.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        eligible.Zone.Should().Be(ZoneType.Exile);
        eligible.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(game.Alice);
    }

    private sealed class KeepOutOfExile(ICard card) : IReplacementEffect<ZoneMoveIntent>
    {
        public bool OneShot => true;
        public object Tag => this;
        public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            intent.Card == card && intent.FromZone == ZoneType.Library && intent.ToZone == ZoneType.Exile;
        public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            intent with { ToZone = ZoneType.Graveyard };
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ExpectsContainedFault]
    public async Task CynicalLoner_AcceptingTheSearchRequiresTakingACard(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var loner = (Permanent)game.Place(game.Alice, "Cynical Loner");
        var found = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var revealed = game.Record<CardRevealedEvent>();
        var shuffled = game.Record<LibraryShuffledEvent>();
        loner.Tap();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueLibraryPick(_ => null);

        await game.BeginStepAsync(StepStateType.PostCombatMain);
        await game.ResolveAsync();

        found.Zone.Should().Be(ZoneType.Graveyard);
        revealed.Should().BeEmpty();
        shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task Boseiju_OnlyReducesGenericManaAndTheTargetControllerMaySearchAfterFailedDestruction(int seats) =>
        PlayChannelSearch("Boseiju, Who Endures", seats);

    internal static async Task PlayChannelSearch(string name, int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var channel = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, "Thalia, Guardian of Thraben");
        game.Place(game.Alice, "Gaddock Teeg");
        var target = game.Place(game.Bob, "Darksteel Myr");
        var noType = game.Place(game.Bob, "Wastes", ZoneType.Library);
        var land = game.Place(game.Bob, "Breeding Pool", ZoneType.Library);
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "C");
        var ability = channel.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Alice, ability, target)).Should().BeFalse();
        game.AddMana(game.Alice, "G");
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueLibraryPick(options =>
        {
            options.Should().ContainSingle().Which.Should().BeSameAs(land);
            return land;
        });
        game.Script(game.Bob).QueueYesNo(false);

        (await game.ActivateAsync(game.Alice, ability, target)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.ManaPool.Colorless.Should().Be(1);
        channel.Zone.Should().Be(ZoneType.Graveyard);
        target.Zone.Should().Be(ZoneType.Battlefield);
        land.Zone.Should().Be(ZoneType.Battlefield);
        noType.Zone.Should().Be(ZoneType.Library);
        shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Bob);
    }
}
