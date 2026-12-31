using System.Text.Json;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class BeholdInAGameTests
{
    [Fact]
    public async Task CausticExhaleAsksWhichDragonAndShowsOnlyTheOneChosen()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Swamp");
        var spell = game.Place(game.Alice, "Caustic Exhale", ZoneType.Hand);
        var permanent = game.Place(game.Alice, "Shivan Dragon");
        var hidden = game.Place(game.Alice, "Hellkite Tyrant", ZoneType.Hand);
        var chosen = game.Place(game.Alice, "Glorybringer", ZoneType.Hand);
        var opposing = game.Place(game.Bob, "Stormbreath Dragon");
        var events = game.Record<CardRevealedEvent>();
        var asked = false;
        game.Script(game.Alice).QueueChoice(options =>
        {
            asked = true;
            options.Should().BeEquivalentTo([permanent, hidden, chosen]);
            HandReveals.IsVisibleTo(chosen, game.Carol).Should().BeFalse();
            return [chosen];
        });

        (await game.CastAsync(game.Alice, spell, opposing)).Should().BeTrue();

        asked.Should().BeTrue();
        events.Should().ContainSingle().Which.Card.Should().BeSameAs(chosen);
        HandReveals.IsVisibleTo(chosen, game.Bob).Should().BeTrue();
        HandReveals.IsVisibleTo(chosen, game.Carol).Should().BeTrue();
        HandReveals.IsVisibleTo(hidden, game.Bob).Should().BeFalse();
        chosen.Zone.Should().Be(ZoneType.Hand);
        permanent.Zone.Should().Be(ZoneType.Battlefield);

        var fork = SandboxGame.From(game.Players, new GameRandom(5),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack,
            game.Services.TurnState, game.Services.Cards);
        var forkedCard = fork.State.PlayerFor(game.Alice).Zones.Hand.GetCards().Single(c => c.InstanceId == chosen.InstanceId);
        var forkedBob = fork.State.PlayerFor(game.Bob);
        HandReveals.IsVisibleTo(forkedCard, forkedBob).Should().BeTrue();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        HandReveals.IsVisibleTo(forkedCard, forkedBob).Should().BeFalse();
        HandReveals.IsVisibleTo(chosen, game.Bob).Should().BeTrue();

        await game.ResolveAsync();
        HandReveals.IsVisibleTo(chosen, game.Bob).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CausticExhaleCanPayManaEvenWithAChoiceOrWhenOnlyTheOpponentHasADragon(bool hasChoice)
    {
        using var game = new TestGame();
        var lands = new[] { game.Place(game.Alice, "Swamp"), game.Place(game.Alice, "Swamp") };
        var opposing = game.Place(game.Bob, "Shivan Dragon");
        if (hasChoice)
        {
            game.Place(game.Alice, "Glorybringer", ZoneType.Hand);
            game.Script(game.Alice).QueueChoice(options =>
            {
                options.OfType<CostOption>().Should().HaveCount(2);
                return [options.OfType<CostOption>().Single(option => option.IsMana)];
            });
        }
        var spell = game.Place(game.Alice, "Caustic Exhale", ZoneType.Hand);
        var events = game.Record<CardRevealedEvent>();

        (await game.CastAsync(game.Alice, spell, opposing)).Should().BeTrue();

        lands.Cast<Permanent>().Should().OnlyContain(land => land.IsTapped);
        events.Should().BeEmpty();
    }

    [Fact]
    public async Task TheSpellCannotBeholdItself()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Plains");
        var spell = game.Place(game.Alice, "Kinsbaile Aspirant", ZoneType.Hand);
        var events = game.Record<CardRevealedEvent>();

        (await game.CastAsync(game.Alice, spell)).Should().BeFalse("the only Kithkin is the spell itself");
        spell.Zone.Should().Be(ZoneType.Hand);
        events.Should().BeEmpty();

        var other = game.Place(game.Alice, "Goldmeadow Stalwart", ZoneType.Hand);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue("the other Kithkin can now pay");
        events.Should().ContainSingle().Which.Card.Should().BeSameAs(other);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelledOrStaleCastChoiceDoesNotRevealOrSubstitute(bool stale)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Swamp");
        var spell = game.Place(game.Alice, "Caustic Exhale", ZoneType.Hand);
        var chosen = game.Place(game.Alice, "Glorybringer", ZoneType.Hand);
        var spare = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var opposing = game.Place(game.Bob, "Stormbreath Dragon");
        var events = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueChoice(_ =>
        {
            if (!stale) throw new CastCancelledException();
            var old = chosen.Ref;
            game.Services.Zones.MoveCard(chosen, ZoneType.Hand, ZoneType.Exile);
            game.Services.Zones.MoveCard(chosen, ZoneType.Exile, ZoneType.Hand);
            chosen.Ref.Should().NotBe(old);
            return [chosen];
        });

        Func<Task> cast = () => game.CastAsync(game.Alice, spell, opposing);
        await cast.Should().ThrowAsync<CastCancelledException>();

        spell.Zone.Should().Be(ZoneType.Hand);
        events.Should().BeEmpty();
        HandReveals.IsVisibleTo(chosen, game.Bob).Should().BeFalse();
        HandReveals.IsVisibleTo(spare, game.Bob).Should().BeFalse();
    }

    [Fact]
    public async Task ACounterAndARecastEachUseTheirOwnRevealWindow()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Caustic Exhale", ZoneType.Hand);
        var first = game.Place(game.Alice, "Glorybringer", ZoneType.Hand);
        var second = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var opposing = game.Place(game.Bob, "Stormbreath Dragon");
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        var events = game.Record<CardRevealedEvent>();
        game.AddMana(game.Alice, "B");
        game.Script(game.Alice).QueueChoice(_ => [first]);
        (await game.CastAsync(game.Alice, spell, opposing)).Should().BeTrue();
        HandReveals.IsVisibleTo(first, game.Bob).Should().BeTrue();

        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!)).Should().BeTrue();
        HandReveals.IsVisibleTo(first, game.Bob).Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Graveyard);
        HandReveals.IsVisibleTo(first, game.Bob).Should().BeFalse();

        game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand);
        game.AddMana(game.Alice, "B");
        game.Script(game.Alice).QueueChoice(_ => [second]);
        (await game.CastAsync(game.Alice, spell, opposing)).Should().BeTrue();
        HandReveals.IsVisibleTo(first, game.Bob).Should().BeFalse();
        HandReveals.IsVisibleTo(second, game.Bob).Should().BeTrue();

        game.Services.Zones.MoveCard(second, ZoneType.Hand, ZoneType.Exile);
        game.Services.Zones.MoveCard(second, ZoneType.Exile, ZoneType.Hand);
        HandReveals.IsVisibleTo(second, game.Bob).Should().BeFalse();
        events.Select(e => e.Card).Should().Equal(first, second);
    }

    [Theory]
    [InlineData("hand")]
    [InlineData("battlefield")]
    [InlineData("decline")]
    [InlineData("cancel")]
    [InlineData("lost control")]
    [InlineData("creature only")]
    public async Task OptionalResolutionBeholdReturnsTheExactObjectAndKeepsIt(string answer)
    {
        using var game = new TestGame(carol: new());
        var player = game.Alice;
        var quality = new BeholdQuality(CardSubtype.Dragon, CreatureOnly: answer == "creature only");
        var hand = game.Place(player, "Nameless Inversion", ZoneType.Hand);
        var borrowed = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var gain = ControlEffects.Gain(borrowed, player);
        game.Services.Effects.Register(gain);
        var change = new DefinedEffect(ContinuousEffectDef.Of(Selector.Source,
            new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Dragon]))),
            Layer.Type, borrowed, player);
        game.Services.Effects.Register(change);
        var opposing = game.Place(game.Carol, "Shivan Dragon");
        var events = game.Record<CardRevealedEvent>();
        BeholdResult? result = null;
        bool seenDuring = false;
        bool asked = false;
        game.Script(player).QueueYesNo(answer != "decline");
        game.Script(player).QueueChoice(options =>
        {
            asked = true;
            options.Should().BeEquivalentTo([borrowed, hand]);
            if (answer == "cancel") throw new CastCancelledException();
            if (answer == "lost control") game.Services.Effects.Unregister(gain);
            return [answer == "hand" ? hand : borrowed];
        });

        game.PushSpell(player, new Instant("Behold instruction", "{0}"),
            new Effect("May behold a Dragon", async context =>
            {
                result = await Behold.MayAsync(context, player, quality, "draw a card", BotIntent.Draw);
                seenDuring = HandReveals.IsVisibleTo(hand, game.Carol);
                game.Services.Effects.Unregister(change);
            }));
        await game.ResolveAsync();

        asked.Should().Be(answer is not ("decline" or "creature only"));
        if (answer == "hand")
        {
            result.Should().Be(new BeholdResult(hand.Ref, BeholdOrigin.Hand, quality));
            events.Should().ContainSingle().Which.Card.Should().BeSameAs(hand);
        }
        else
        {
            result.Should().Be(answer is "battlefield" or "creature only" ? new BeholdResult(borrowed.Ref, BeholdOrigin.Battlefield, quality) : null);
            events.Should().BeEmpty();
        }
        CurrentCharacteristics.HasSubtype(borrowed, CardSubtype.Dragon).Should().BeFalse();
        seenDuring.Should().Be(answer == "hand");
        HandReveals.IsVisibleTo(hand, game.Carol).Should().BeFalse();
        hand.Zone.Should().Be(ZoneType.Hand);
        borrowed.Zone.Should().Be(ZoneType.Battlefield);
        opposing.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsBeholdPublicObjectsForABenefitAndDeclineWithoutOne(bool clientBot)
    {
        using var game = new TestGame();
        var player = game.Alice;
        var permanent = game.Place(player, "Shivan Dragon");
        var handCard = game.Place(player, "Glorybringer", ZoneType.Hand);
        game.Place(player, "Mountain", ZoneType.Library); // a draw from an empty library is no benefit
        game.AddMana(player, "1");
        var bot = clientBot
            ? (IPlayerAgent)new BotPlayerAgent(player, new BotConfig("Burn", PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.SetAgent(player, bot);
        var events = game.Record<CardRevealedEvent>();
        var mixedOffers = 0;
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is Majik.Core.Decisions.YesNo { Offer: { } offer }
                && (offer.Mana.CheapestTotal > 0 || offer.OtherCosts.Count > 1)) mixedOffers++;
        };
        BeholdResult? accepted = null;
        BeholdResult? declined = null;
        bool? paidWithMana = null;
        bool? paidWithDiscard = null;
        var quality = new BeholdQuality(CardSubtype.Dragon);
        game.PushSpell(player, new Instant("Bot behold offers", "{0}"),
            new Effect("Offer behold with and without a benefit", async context =>
            {
                accepted = await Behold.MayAsync(context, player, quality, "draw a card", BotIntent.Draw);
                declined = await Behold.MayAsync(context, player, quality, "do nothing", BotIntent.None);
                paidWithMana = await ResolutionPayment.TryPayAsync(PaymentOffer.MayPay(
                    player, ManaCost.Parse("{1}"), context.SourceCard, "draw a card", BotIntent.Draw,
                    [new BeholdAdditionalCost(quality)]), context);
                paidWithDiscard = await ResolutionPayment.TryPayAsync(PaymentOffer.MayPay(
                    player, ManaCost.Zero, context.SourceCard, "draw a card", BotIntent.Draw,
                    [new BeholdAdditionalCost(quality), new DiscardACardAdditionalCost()]), context);
            }));
        await game.ResolveAsync();

        accepted.Should().Be(new BeholdResult(permanent.Ref, BeholdOrigin.Battlefield, quality));
        declined.Should().BeNull();
        paidWithMana.Should().BeFalse();
        paidWithDiscard.Should().BeFalse();
        mixedOffers.Should().Be(2);
        player.ManaPool.Units.Should().ContainSingle();
        handCard.Zone.Should().Be(ZoneType.Hand);
        events.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASourceThatReturnedToHandCanBeBeheld(bool anotherDragon)
    {
        using var game = new TestGame();
        var player = game.Alice;
        var dragon = game.Place(player, "Shivan Dragon");
        var quality = new BeholdQuality(CardSubtype.Dragon);
        BeholdResult? result = null;
        var ability = new ActivatedAbility(dragon, player, effects:
        [
            new Effect("May behold a Dragon", async context =>
                result = await Behold.MayAsync(context, player, quality, "draw a card", BotIntent.Draw)),
        ]);
        dragon.AddAbility(ability);
        game.Script(player).QueueYesNo(true);
        if (anotherDragon)
        {
            var spare = game.Place(player, "Glorybringer", ZoneType.Hand);
            game.Script(player).QueueChoice(choices =>
            {
                choices.Should().BeEquivalentTo([spare, dragon]);
                return [dragon];
            });
        }
        var reveals = game.Record<CardRevealedEvent>();

        (await game.ActivateAsync(player, ability)).Should().BeTrue();
        game.Leave(dragon, ZoneType.Hand);
        await game.ResolveAsync();

        result.Should().Be(new BeholdResult(dragon.Ref, BeholdOrigin.Hand, quality));
        reveals.Should().ContainSingle().Which.Card.Should().BeSameAs(dragon);
        dragon.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task ABeheldCardStaysVisibleDuringTheSpellEntryQuestion()
    {
        using var game = new TestGame();
        var player = game.Alice;
        var creature = game.Place(player, "Skarrgan Hellkite", ZoneType.Hand);
        var chosen = game.Place(player, "Shivan Dragon", ZoneType.Hand);
        var definition = SpellDefinition.Of() with { AdditionalCosts = [new BeholdAdditionalCost(CardSubtype.Dragon)] };
        var flow = new SpellCastFlow(game.Services.Stack, game.Services.Zones, game.Services.EventBus);
        game.AddMana(player, "3RR");
        game.Script(player).QueueYesNo(true);
        var sawEntryQuestion = false;
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is not Majik.Core.Decisions.YesNo choice
                || !choice.Context.Prompt.StartsWith("Riot:", StringComparison.Ordinal)) return;
            sawEntryQuestion = true;
            HandReveals.IsVisibleTo(chosen, game.Bob).Should().BeTrue();
        };

        await flow.CastAsync(player, creature, definition, game.Script(player), game.Context(),
            payment: CastPayment.InFlow(PaymentContext.For(player)));
        await game.ResolveAsync();

        sawEntryQuestion.Should().BeTrue();
        creature.Zone.Should().Be(ZoneType.Battlefield);
        HandReveals.IsVisibleTo(chosen, game.Bob).Should().BeFalse();
    }

    [Fact]
    public async Task CastingCanBeholdTheSameHandCardItThenDiscards()
    {
        using var game = new TestGame();
        var player = game.Alice;
        var spell = game.Place(player, new Instant("Behold and discard", "{R}"), ZoneType.Hand);
        var dragon = game.Place(player, "Shivan Dragon", ZoneType.Hand);
        var definition = SpellDefinition.Of() with
        {
            AdditionalCosts = [new DiscardACardAdditionalCost(), new BeholdAdditionalCost(CardSubtype.Dragon)],
        };
        var flow = new SpellCastFlow(game.Services.Stack, game.Services.Zones, game.Services.EventBus);
        var reveals = game.Record<CardRevealedEvent>();
        game.AddMana(player, "R");

        await flow.CastAsync(player, spell, definition, game.Script(player), game.Context(),
            payment: CastPayment.InFlow(PaymentContext.For(player)));

        reveals.Should().ContainSingle().Which.Card.Should().BeSameAs(dragon);
        dragon.Zone.Should().Be(ZoneType.Graveyard);
        HandReveals.IsVisibleTo(dragon, game.Bob).Should().BeFalse();
    }

    [Fact]
    public async Task FacadeReplayRestoresJustTheHandCardChosenThroughTheExistingCommand()
    {
        static LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(34894));
            var table = LiveTable.Create(
                new Seat(Hand: ["Caustic Exhale", "Glorybringer", "Hellkite Tyrant"], Battlefield: ["Swamp", "Shivan Dragon"]),
                new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        var live = Position();
        using var facade = live.Facade;
        var cast = live.In(live.Alice, ZoneType.Hand, "Caustic Exhale");
        var chosen = live.In(live.Alice, ZoneType.Hand, "Hellkite Tyrant");
        live.ChoiceAnswer = prompt =>
        {
            if (prompt.Label?.Contains("behold a Dragon", StringComparison.Ordinal) != true) return null;
            prompt.ExpectedKinds.Should().Contain(nameof(ChoiceCommand));
            prompt.ExpectedKinds.Should().Contain(nameof(CancelCastCommand));
            prompt.Candidates!.Select(c => c.Name).Should().BeEquivalentTo(["Shivan Dragon", "Glorybringer", "Hellkite Tyrant"]);
            Revealed(facade).Should().BeEmpty();
            return new ChoiceCommand(prompt.ChoiceView!.Kind, [chosen.InstanceId]);
        };
        GameSnapshot? save = null;
        live.Observe = prompt =>
        {
            if (save is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) || live.StackCount != 1) return;
            Revealed(facade).Should().Equal(chosen.InstanceId);
            save = facade.SaveSnapshot();
        };
        await live.RunAsync(live.InMain(() => LiveTable.Cast(cast)));
        live.Problems.Should().BeEmpty();
        save.Should().NotBeNull();
        Revealed(facade).Should().BeEmpty();

        var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!;
        using var replay = await GameFacade.FromSnapshot(roundTrip, () => Position().Facade).WaitAsync(HangGuard.Bound);
        replay.LiveStack.Count.Should().Be(1);
        Revealed(replay).Should().Equal(chosen.InstanceId);

        static IEnumerable<Guid> Revealed(GameFacade game) =>
            game.GetStateFor(game.Seats[2].Id)!.Players.Single(seat => seat.Id == game.Alice.Id).Hand.Cards
                .Where(card => card.IsRevealed).Select(card => card.InstanceId);
    }
}
