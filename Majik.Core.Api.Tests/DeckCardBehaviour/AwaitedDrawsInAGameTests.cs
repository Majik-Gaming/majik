using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>CR 121.6, 614.11. Each draw can suspend play for the player who would draw.</summary>
[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("Checks when each draw replacement is offered and how resolution resumes after the player's choice.")]
public sealed class AwaitedDrawsInAGameTests
{
    [Theory]
    [InlineData("Hallowed Moonlight", 1)]
    [InlineData("Visions of Beyond", 1)]
    public async Task LegacySpellFactoriesOfferEachReplacement(string name, int count)
    {
        using var game = NewGame();
        var replacement = AddReplacement(game);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        // These names may also have generated definitions. Exercise the factory
        // body itself while resolving the spell on the real stack.
        var effects = name switch
        {
            "Hallowed Moonlight" => HallowedMoonlightFactory.BuildResolveEffect(game.Alice, game.Services.Replacements),
            "Visions of Beyond" => VisionsOfBeyondFactory.BuildResolveEffect(game.Alice, game.Players),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        game.PushSpell(game.Alice, spell, [.. effects]);
        await game.ResolveAsync();

        replacement.Asked.Should().Equal(Enumerable.Repeat(game.Alice, count));
    }

    [Theory]
    [InlineData("Pearl of Wisdom")]
    [InlineData("Of One Mind")]
    public async Task CostReducedDrawSpellsOfferEachReplacement(string name)
    {
        using var game = NewGame();
        var replacement = AddReplacement(game);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{U}");

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        replacement.Asked.Should().Equal(game.Alice, game.Alice);
    }

    [Fact]
    public async Task TreasureCruiseOffersAReplacementForEachOfItsDraws()
    {
        using var game = NewGame();
        var replacement = AddReplacement(game);
        var cruise = game.Place(game.Alice, "Treasure Cruise", ZoneType.Hand);
        game.AddMana(game.Alice, "{7}{U}");

        (await game.CastAsync(game.Alice, cruise)).Should().BeTrue();
        await game.ResolveAsync();

        replacement.Asked.Should().Equal(game.Alice, game.Alice, game.Alice);
    }

    [Fact]
    public async Task AcceptingTheReplacementDoesNotSkipTheLifeLossAfterTheDraws()
    {
        using var game = NewGame();
        var replacement = AddReplacement(game, (player, _) => player.LifeTotal.Should().Be(20));
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        var sign = game.Place(game.Alice, "Sign in Blood", ZoneType.Hand);
        game.AddMana(game.Alice, "BB");
        var library = game.Alice.Zones.Library.Count;

        (await game.CastAsync(game.Alice, sign, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();

        replacement.Asked.Should().Equal(game.Alice, game.Alice);
        game.Alice.Zones.Library.Count.Should().Be(library);
        game.Alice.LifeTotal.Should().Be(18);
    }

    [Theory]
    [InlineData("Street Wraith", "", ZoneType.Hand)]
    [InlineData("Castle Locthwain", "1BB", ZoneType.Battlefield)]
    [InlineData("Clue", "2", ZoneType.Battlefield)]
    public async Task ActivatedDrawOffersReplacement(string name, string mana, ZoneType zone)
    {
        using var game = NewGame();
        var replacement = AddReplacement(game);
        var source = name == "Clue"
            ? TokenFactory.CreatePredefined(PredefinedToken.Clue, game.Alice).Single()
            : game.Place(game.Alice, name, zone);
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        var ability = source.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();

        replacement.Asked.Should().Equal(game.Alice);
    }

    [Fact]
    public async Task LoyaltyDrawFinishesBeforeFollowingInstructions()
    {
        using var game = NewGame();
        var replacement = AddReplacement(game);
        var walker = game.Place(game.Alice, "Jace, the Mind Sculptor");
        var ability = walker.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == 0);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(ability, []))).Should().BeTrue();
        await game.ResolveAsync();

        replacement.Asked.Should().Equal(game.Alice, game.Alice, game.Alice);
    }

    [Fact]
    public async Task ConniveDrawsBeforeChoosingADiscard()
    {
        using var game = NewGame();
        var replacement = AddReplacement(game);
        game.Place(game.Alice, "Ledger Shredder");
        var discard = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(discard);
        for (var i = 0; i < 2; i++)
        {
            var fog = game.Place(game.Alice, "Fog", ZoneType.Hand);
            game.AddMana(game.Alice, "G");
            (await game.CastAsync(game.Alice, fog)).Should().BeTrue();
            await game.ResolveAsync();
        }

        replacement.Asked.Should().Equal(game.Alice);
        discard.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task SagaRummageOffersTheReplacementAfterDiscarding()
    {
        using var game = NewGame();
        var saga = (Permanent)game.Place(game.Alice, "Fable of the Mirror-Breaker", ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        (await game.CastAsync(game.Alice, saga)).Should().BeTrue();
        await game.ResolveAsync();
        var discard = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(discard);
        var replacement = AddReplacement(game, (_, _) => discard.Zone.Should().Be(ZoneType.Graveyard));

        CountersService.Add(saga, CounterType.Lore, byEffect: false, putBy: game.Alice);
        await game.ResolveAsync();

        replacement.Asked.Should().Equal(game.Alice);
    }

    [Fact]
    public async Task OffStackManaAbilityCanAskBeforeTheDraw()
    {
        using var game = NewGame();
        var replacement = AddReplacement(game);
        var source = game.Place(game.Alice, "Chromatic Sphere");
        game.AddMana(game.Alice, "C");
        var ability = source.Abilities.OfType<IManaAbility>().First();

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();

        replacement.Asked.Should().Equal(game.Alice);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheGiftRecipientCanReplaceTheLegacyCastTimeDraw(bool bobLeaves)
    {
        using var game = NewGame(seats: 4);
        Task? departure = null;
        var replacement = AddReplacement(game, (player, _) =>
        {
            if (bobLeaves) departure = game.Game.ConcedeWhenNextChecked(player);
        });
        var lookup = new ScryfallCardFactory(EmbeddedCardRepository.Shared);
        var legacyName = NamedSpellDefinitions.Names.Concat(NamedSpellDefinitions.AdaptedNames)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .FirstOrDefault(name => NamedCardFactory.DeclaredDefinitionOf(name) is null
                && EmbeddedCardRepository.Shared.GetByName(name)?.Layout == "normal"
                && lookup.LookupSpellDefinition(name, game.Alice, target => target, game.Services.Stack)
                    is { TargetRequests.Count: 0, Modes.Count: 0, HasVariableX: false }
                    and ({ AdditionalCosts: null } or { AdditionalCosts.Count: 0 }));
        legacyName.Should().NotBeNull("the gift game needs an untargeted legacy cast-time lookup");
        var source = game.Place(game.Alice, new CardGiftSpell(legacyName!), ZoneType.Hand);
        game.Script(game.Alice).QueueGiftRecipient(game.Bob);
        game.AddMana(game.Alice, "2U");

        (await game.CastAsync(game.Alice, source)).Should().BeTrue();

        replacement.Asked.Should().Equal(game.Bob);
        if (bobLeaves)
        {
            departure.Should().NotBeNull();
            await departure!.WaitAsync(HangGuard.Bound);
        }
        game.Bob.CardsDrawnThisTurn.Should().Be(bobLeaves ? 0 : 1);
        game.Alice.Zones.Hand.CardsView.Should().BeEmpty();
        source.Zone.Should().Be(ZoneType.Stack);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WheelDrawsAskEachLiveSeatInTurnOrder(bool bobLeaves)
    {
        using var game = NewGame(seats: 4);
        Task? departure = null;
        var replacement = AddReplacement(game, (player, _) =>
        {
            if (bobLeaves && player == game.Bob)
                departure ??= game.Game.ConcedeWhenNextChecked(player);
        });
        var wheel = game.Place(game.Alice, "Wheel of Fortune", ZoneType.Hand);
        game.PushSpell(game.Alice, wheel, [.. WheelOfFortuneFactory.BuildResolveEffect(game.Players)]);
        await game.ResolveAsync();

        if (bobLeaves)
        {
            departure.Should().NotBeNull();
            await departure!.WaitAsync(HangGuard.Bound);
            game.Bob.CardsDrawnThisTurn.Should().Be(0);
        }
        replacement.Asked.Should().Equal(game.Players.SelectMany(p =>
            Enumerable.Repeat(p, bobLeaves && p == game.Bob ? 1 : 7)));
    }

    private static TestGame NewGame(int seats = 2)
    {
        var seat = new TestSeat(Deck: ["Forest", "Swamp", "Island", "Forest", "Swamp", "Island", "Forest", "Swamp"]);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }

    private static AskingDrawReplacement AddReplacement(TestGame game, Action<Player, int>? observe = null)
    {
        var replacement = new AskingDrawReplacement(observe);
        foreach (var player in game.Players)
            game.Script(player).OtherOptionalAnswer = static () => false;
        game.Services.Replacements.Register(replacement);
        return replacement;
    }

    // Borrow a name that still goes through the cast-time lookup to exercise the legacy gift hook.
    private sealed class CardGiftSpell(string name) : Instant(name, "2U"), ICardDrawGiftClause
    {
        public string Description => "a card";
    }

    private sealed class AskingDrawReplacement(Action<Player, int>? observe) : IReplacementEffect<DrawCardIntent>
    {
        internal List<Player> Asked { get; } = [];
        public bool OneShot => false;
        public object Tag => this;
        public bool RequiresChoice => true;

        public bool Applies(DrawCardIntent intent, IReadOnlyList<object> history) => true;

        public DrawCardIntent Replace(DrawCardIntent intent, IReadOnlyList<object> history) => intent;

        public async ValueTask<DrawCardIntent?> ReplaceAsync(
            DrawCardIntent intent, IReadOnlyList<object> history, ResolutionContext context)
        {
            var player = intent.Player;
            var decisions = context.DecisionsOf(player);
            if (decisions is null) return intent;
            Asked.Add(player);
            observe?.Invoke(player, Asked.Count);
            var accepted = await decisions.Ask(new YesNo(player,
                new DecisionContext(DecisionReason.May, "Skip this draw?") { View = context.Game, Origin = ChoiceOrigin.Rule }), context.Ct);
            return accepted == true ? null : intent;
        }
    }
}
