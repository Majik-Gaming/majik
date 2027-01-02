using FluentAssertions;
using Majik.Bot;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Domain.DomainEvents;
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
        if (chosen is not null) game.Script(game.Alice).QueueFromRevealed((_, options) => options.Single(card => card == chosen));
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
        game.Script(game.Alice).QueueFromRevealed((shown, options) =>
        {
            shown.Should().ContainSingle().Which.Should().BeSameAs(eligible);
            return options.Should().ContainSingle().Which;
        });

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

    // CR 701.23d: Entomb must find a card. Cynical Loner can decline the search entirely.
    [Theory]
    [InlineData("Cynical Loner", false, false)]
    [InlineData("Cynical Loner", false, true)]
    [InlineData("Cynical Loner", true, false)]
    [InlineData("Cynical Loner", true, true)]
    [InlineData("Entomb", false, false)]
    [InlineData("Entomb", false, true)]
    [InlineData("Entomb", true, false)]
    [InlineData("Entomb", true, true)]
    public async Task EachBotSearchesForTheGraveyardAccordingToTheVisiblePayoff(string name, bool desktop, bool hasPayoff)
    {
        using var game = new TestGame();
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Swamp");
        if (hasPayoff) game.Place(game.Alice, "Zombify", ZoneType.Hand);
        var dear = game.Place(game.Alice, "Colossal Dreadmaw", ZoneType.Library);
        var cheap = game.Place(game.Alice, "Memnite", ZoneType.Library);
        var moves = game.Record<CardMovedEvent>();
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.SetTurn(game.Alice);
        if (name == "Entomb")
        {
            game.AddMana(game.Alice, "B");
            (await game.CastAsync(game.Alice, game.Place(game.Alice, name, ZoneType.Hand))).Should().BeTrue();
        }
        else ((Permanent)game.Place(game.Alice, name)).Tap();
        game.SetAgent(game.Alice, desktop
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 29))
            : new HeuristicBotAgent());

        if (name == "Entomb") await game.ResolveAsync();
        else await game.BeginStepAsync(StepStateType.PostCombatMain);

        var found = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Graveyard);
        if (hasPayoff)
            found.Should().ContainSingle().Which.Card.Should().BeSameAs(dear);
        else if (name == "Entomb")
            found.Should().ContainSingle().Which.Card.Should().BeSameAs(cheap);
        else
        {
            found.Should().BeEmpty();
            shuffled.Should().BeEmpty();
        }
    }

    // CR 505.1b: a later main phase of the same turn is not the second one.
    [Fact]
    public async Task Survival_LooksOnlyAtTheSecondMainPhaseOfItsControllersTurn()
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(seat, seat);
        var survivor = (Permanent)game.Place(game.Alice, "Cautious Survivor");
        game.Services.Registries.AdditionalCombats.EnqueueAdditional(followedByMainPhase: true);
        game.Services.Registries.AdditionalCombats.EnqueueAdditional(followedByMainPhase: true);
        var mains = 0;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (!survivor.IsTapped) survivor.Tap();
            if (step.StepType == StepStateType.PostCombatMain) mains++;
        });
        var life = game.Alice.LifeTotal;

        await game.RunTurnAsync(game.Alice);
        mains.Should().BeGreaterThan(1);
        await game.RunTurnAsync(game.Bob, 3);

        game.Alice.LifeTotal.Should().Be(life + 2);
    }

    // CR 118.9, 601.2a: the spell being cast has left the hand, so it can't be the black card that pays for it.
    [Fact]
    public async Task Unmask_IsNotTheBlackCardThatPaysForIt()
    {
        using var game = new TestGame();
        var unmask = game.Place(game.Alice, "Unmask", ZoneType.Hand);
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var taken = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.SetTurn(game.Alice);
        Offers().Should().BeEmpty();
        var paid = game.Place(game.Alice, "Duress", ZoneType.Hand);

        var way = Offers().Should().ContainSingle().Which;
        game.Script(game.Alice).QueueTargets([game.Bob]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(unmask, [], AlternativeCost: way.Alternative)
            { PermissionOfferId = way.Id })).Should().BeTrue();
        await game.ResolveAsync();

        paid.Zone.Should().Be(ZoneType.Exile);
        taken.Zone.Should().Be(ZoneType.Graveyard);

        CastOption[] Offers()
        {
            var context = game.Context();
            var dryRun = new OfferDryRun(context, game.Services.Effects);
            return [.. CastOptions.Candidates(game.Alice, context).Where(way => ReferenceEquals(way.Card, unmask))
                .Select(dryRun.Offer).OfType<CastOption>()];
        }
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
