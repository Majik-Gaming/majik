using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily("living-weapon", EquippedCommanderManaValueFamily.FamilyName)]
public sealed class TangleweaveArmorInAGameTests
{
    internal const string Armor = "Tangleweave Armor";
    private const string Ghalta = "Ghalta, Primal Hunger";
    private const string HighPartner = "Kodama of the East Tree";
    private const string LowPartner = "Tana, the Bloodsower";
    private const string Opponent = "Isamaru, Hound of Konda";
    private const string Bears = "Grizzly Bears";
    private const string Bonus = "Equipped creature gets +X/+X, where X is the greatest mana value among your commanders.";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Plays(CardEntity card, PrintedLine line) => card.Name == Armor && line.Number is 1 or 2;

    [Fact]
    public Task ThePrintedCastCreatesAZeroZeroBeforeAttachingAndEquipMovesTheBonus() => CastAndReequip();

    internal static async Task CastAndReequip()
    {
        var seat = new TestSeat(Commanders: [Ghalta]);
        using var game = new TestGame(seat, seat, format: GameFormat.Commander);
        var armor = (Permanent)game.Place(game.Alice, Armor, ZoneType.Hand);
        var host = (Permanent)game.Place(game.Alice, Bears);
        var germ = await CastAndAttach(game, game.Alice, armor, 12);

        var equip = armor.Abilities.OfType<EquipActivatedAbility>().Should().ContainSingle().Which;
        equip.EquipCost.ToBraceString().Should().Be("{4}");
        game.AddMana(game.Alice, "3");
        (await game.ActivateAsync(game.Alice, equip, host)).Should().BeFalse();
        armor.AttachedTo.Should().BeSameAs(germ);
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, equip, host)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        armor.AttachedTo.Should().BeSameAs(host);
        Stats(host).Should().Be((14, 14));
        game.Alice.Zones.Battlefield.CardsView.Should().NotContain(germ);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StrictCommanderGamesCastTheArmorAtBothSeatCounts(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Armor], repository, seats).Should().BeEmpty();
        DeckCheck.Problems([new(Ghalta, 1, IsCommander: true), new(Armor, 1), new("Forest", 98)],
            [], GameFormat.Commander, repository, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Armor, .. Enumerable.Repeat("Forest", 98)], Commanders: [Ghalta]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var armor = (Permanent)you.Zones.Library.CardsView.Single(card => card.Name == Armor);
        game.Services.Zones.MoveCard(armor, ZoneType.Library, ZoneType.Hand);
        await CastAndAttach(game, you, armor, 12);
        game.Players.Where(player => player != you).Should().OnlyContain(player => player.Zones.Battlefield.Count == 0);
    }

    [Theory]
    [InlineData(ZoneType.Command)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Library)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Battlefield)]
    public void GreatestValueComesFromTheOwnersTwoDesignatedCardsInAnyZone(ZoneType zone)
    {
        using var game = Partners(opponent: Ghalta);
        var high = game.CommandersOf(game.Alice).Single(card => card.Name == HighPartner);
        if (zone != ZoneType.Command) game.Place(zone == ZoneType.Battlefield ? game.Bob : game.Alice, high, zone);
        var host = Put(game, game.Alice, Bears);
        Put(game, game.Alice, "Darksteel Colossus");
        var armor = Attach(game, game.Alice, host);
        Stats(host).Should().Be((8, 8));
        var calculated = Majik.Core.Layers.Legacy.LegacyBoard.Capture(game.Game).Compute();
        calculated[host.Ref].Power.Should().Be(8);
        calculated[host.Ref].Toughness.Should().Be(8);
        armor.AttachedTo.Should().BeSameAs(host);

        if (zone is ZoneType.Hand or ZoneType.Library)
        {
            var snapshot = StateSnapshotter.Snapshot(Guid.Empty, 1, StepStateType.PreCombatMain, game.Alice,
                game.Players, game.Services.Stack, viewer: game.Bob);
            var alice = snapshot.Players.Single(player => player.Id == game.Alice.Id);
            var hidden = (zone == ZoneType.Hand ? alice.Hand : alice.Library).Cards;
            hidden.Should().ContainSingle().Which.Name.Should().Be("(hidden)");
            hidden.Should().NotContain(card => card.InstanceId == high.InstanceId);
            alice.Battlefield.Cards.Single(card => card.InstanceId == host.InstanceId).Power.Should().Be(8);
        }
    }

    [Theory]
    [InlineData(ZoneType.Command)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Library)]
    public async Task AProjectedPaymentCountsTheArmorBonusWithoutCapturingUnrelatedHiddenCards(ZoneType zone)
    {
        using var game = Partners(opponent: Ghalta);
        var you = game.Alice;
        var commander = game.CommandersOf(you).Single(card => card.Name == HighPartner);
        if (zone != ZoneType.Command) game.Place(you, commander, zone);
        var host = Put(game, you, Bears);
        Attach(game, you, host);
        game.Place(game.Bob, "Tarmogoyf", ZoneType.Library);
        var first = MakeSource("First black source");
        var second = MakeSource("Second black source");
        var request = TestPayments.Request(you, "BB");
        request.Proposal.Should().NotBeNull();
        request.CheckSources([first, second]).Should().BeNull();
        var plan = request.PlanFrom([first, second]);
        (await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid.Should().BeTrue();

        Stats(host).Should().Be((8, 8));
        commander.Zone.Should().Be(zone);

        Permanent MakeSource(string name)
        {
            var source = game.Place(you, new Artifact(name, ""));
            source.AddAbility(new ManaAbility(source, you, ManaCost.Parse("B"), ManaRead.Controls(source,
                ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(8))));
            return source;
        }
    }

    [Fact]
    public async Task ADesignatedCommanderSpellCountsEveryAnnouncedXOnlyWhileItIsOnTheStack()
    {
        using var game = new TestGame(new(Commanders: ["Walking Ballista"]),
            new(Commanders: [Opponent]), format: GameFormat.Commander);
        var commander = game.CommandersOf(game.Alice).Single();
        game.Place(game.Alice, commander, ZoneType.Hand);
        var host = Put(game, game.Alice, Bears);
        Attach(game, game.Alice, host);
        Stats(host).Should().Be((2, 2));
        game.Script(game.Alice).QueueX(3);
        game.AddMana(game.Alice, "6");
        (await game.CastAsync(game.Alice, commander)).Should().BeTrue();
        commander.Zone.Should().Be(ZoneType.Stack);
        Stats(host).Should().Be((8, 8));
        Majik.Core.Layers.Legacy.LegacyBoard.Capture(game.Game).Compute()[host.Ref].Power.Should().Be(8);
        await game.ResolveAsync();
        commander.Zone.Should().Be(ZoneType.Battlefield);
        Stats(host).Should().Be((2, 2));
    }

    [Fact]
    public async Task TheLibraryOfferKeepsTheCommandersManaValueBeforeAndAfterACanceledCast()
    {
        using var game = new TestGame(new(Commanders: [Ghalta]), new(Commanders: [Opponent]),
            format: GameFormat.Commander, playersGame: true);
        var you = game.Alice;
        game.SetTurn(you);
        var commander = game.CommandersOf(you).Single();
        game.Place(you, commander, ZoneType.Library);
        var next = game.Place(you, "Forest", ZoneType.Library);
        var library = Assert.IsType<Zone>(you.Zones.Library);
        library.CardsView.Should().Equal(commander, next);
        var host = Put(game, you, Bears);
        Attach(game, you, host);
        LibraryTopPlayPermissions.AddGrant(new object(), you, TopPlayFilter.Creatures);
        var forests = new[] { Put(game, you, "Forest"), Put(game, you, "Forest") };

        AssertOffer();
        Stats(host).Should().Be((14, 14));
        AssertOffer();
        AssertProjectedLibrary();

        game.Script(you).QueueMana(_ =>
        {
            library.CardsView.Should().Equal(next);
            return PaymentAnswer.Cancelled;
        });
        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(you, commander));

        library.CardsView.Should().Equal(commander, next);
        AssertOffer();
        AssertProjectedLibrary();
        Stats(host).Should().Be((14, 14));
        forests.Should().OnlyContain(forest => !forest.IsTapped);
        game.Script(you).QueueMana(payment => payment.AnswerFrom(forests));
        Assert.True(await game.CastAsync(you, commander));
        commander.Zone.Should().Be(ZoneType.Stack);
        forests.Should().OnlyContain(forest => forest.IsTapped);

        void AssertOffer()
        {
            var actions = PriorityLegalActions.Build(game.Context(you), game.Services.Effects);
            actions.CastableCardIds.Should().Contain(commander.InstanceId);
            var option = Assert.Single(actions.CastOptions ?? [], option => option.CardInstanceId == commander.InstanceId);
            option.ManaCost.Should().Be("{G}{G}");
        }

        void AssertProjectedLibrary()
        {
            using var projected = library.ReadWithout(commander);
            library.CardsView.Should().Equal(next);
            game.Game.CommanderCardsOf(you).Should().Equal(commander);
            var view = LayerShadow.ViewOf(game.Game);
            view.Board.Find(((Card)commander).Ref).Should().BeNull();
            LayerShadow.Compare(game.Game, view).Should().BeEmpty();
            library.CardsView.Should().Equal(next);
        }
    }

    [Fact]
    public async Task ThundermaneCanCastTheCommanderWithHasteUsingTheArmoredCreaturesPower()
    {
        using var game = new TestGame(new(Commanders: [Ghalta]), new(Commanders: [Opponent]),
            format: GameFormat.Commander, playersGame: true);
        var you = game.Alice;
        game.SetTurn(you);
        var commander = (Permanent)game.CommandersOf(you).Single();
        game.Place(you, commander, ZoneType.Library);
        var bearer = Put(game, you, Bears);
        Attach(game, you, bearer);
        Put(game, you, "Thundermane Dragon");
        var forests = new[] { Put(game, you, "Forest"), Put(game, you, "Forest") };

        var offers = PriorityLegalActions.Build(game.Context(you), game.Services.Effects).CastOptions ?? [];
        var offer = Assert.Single(offers, option => option.CardInstanceId == commander.InstanceId
            && option.Id == "normal" + PlayPermissions.TopHasteWaySuffix);
        offer.ManaCost.Should().Be("{G}{G}");
        Stats(bearer).Should().Be((14, 14));
        game.Script(you).QueueMana(payment => payment.AnswerFrom(forests));
        var cast = new PriorityAction.CastSpell(commander, []) { LibraryHaste = true };
        Assert.True(await game.ActAsync(you, cast));
        forests.Should().OnlyContain(forest => forest.IsTapped);

        await game.ResolveAsync();
        commander.Zone.Should().Be(ZoneType.Battlefield);
        commander.HasEffectiveKeyword("Haste").Should().BeTrue();
        Stats(bearer).Should().Be((14, 14));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommanderFaceOffersKeepTheirManaAndLayerReadsSeparate(bool backFirst)
    {
        using var game = new TestGame(new(Commanders: ["Birgi, God of Storytelling"]), new(Commanders: [Opponent]),
            format: GameFormat.Commander);
        var you = game.Alice;
        game.SetTurn(you);
        var commander = game.CommandersOf(you).Single();
        game.AddMana(you, "2R");
        (await game.CastAsync(you, commander)).Should().BeTrue();
        await game.ResolveAsync();
        game.Place(you, commander, ZoneType.Command);
        var marwyn = Put(game, game.Bob, "Marwyn, the Nurturer");
        game.Services.Effects.Register(ControlEffects.Gain(marwyn, you));
        marwyn.ClearSummoningSickness();
        Attach(game, you, marwyn);
        var mountain = Put(game, you, "Mountain");
        var context = game.Context(you);

        var dry = new OfferDryRun(context, game.Services.Effects);
        dry.WhyNotCast(commander, null, null, backFace: backFirst).Should().BeNull();
        AssertStandingFace();
        dry.WhyNotCast(commander, null, null, backFace: !backFirst).Should().BeNull();
        AssertStandingFace();
        dry.Mana.Potential.Should().Be(5);
        AssertOffers();

        var card = Assert.IsAssignableFrom<Card>(commander);
        var back = card.MdfcState!.CastableBackFace!.SpellFace;
        using (card.ReadAsFace(back))
        {
            Stats(marwyn).Should().Be((6, 6));
            using (card.ReadAsFace(null))
                Stats(marwyn).Should().Be((4, 4));
            Stats(marwyn).Should().Be((6, 6));
        }
        AssertStandingFace();

        var cast = new PriorityAction.CastSpell(commander, [], MdfcBackFace: true);
        game.Script(you).QueueMana(payment =>
        {
            AssertProposedFace(payment);
            return PaymentAnswer.Cancelled;
        });
        await Assert.ThrowsAsync<CastCancelledException>(() => game.ActAsync(you, cast));
        mountain.IsTapped.Should().BeFalse();
        marwyn.IsTapped.Should().BeFalse();
        game.Services.Stack.BeingCast.Should().BeEmpty();
        AssertStandingFace();
        AssertOffers();

        game.Script(you).QueueMana(payment =>
        {
            AssertProposedFace(payment);
            return payment.AnswerFrom([mountain, marwyn]);
        });
        (await game.ActAsync(you, cast)).Should().BeTrue();
        var spell = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
        game.Game.Commanders.Of(spell.Card).Should().Be(game.Game.Commanders.Of(commander));
        spell.Card.Name.Should().StartWith("Harnfel");
        spell.Controller.Should().BeSameAs(you);
        spell.TotalManaSpentThisCast.Should().Be(7);
        Stats(marwyn).Should().Be((6, 6));
        mountain.IsTapped.Should().BeTrue();
        marwyn.IsTapped.Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();

        void AssertStandingFace()
        {
            commander.Zone.Should().Be(ZoneType.Command);
            commander.Name.Should().Be("Birgi, God of Storytelling");
            marwyn.Controller.Should().BeSameAs(you);
            Stats(marwyn).Should().Be((4, 4));
            foreach (var viewer in game.Players)
            {
                var view = StateSnapshotter.Snapshot(Guid.Empty, 1, StepStateType.PreCombatMain, you,
                    game.Players, game.Services.Stack, viewer);
                var visible = view.Players.Single(p => p.Id == you.Id).Battlefield.Cards
                    .Single(card => card.InstanceId == marwyn.InstanceId);
                (visible.Power, visible.Toughness).Should().Be(((int?)4, (int?)4));
            }
            LayerShadow.Compare(game.Game).Should().BeEmpty();
        }

        void AssertOffers()
        {
            CastOptions.Candidates(you, context).Where(option => ReferenceEquals(option.Card, commander))
                .Select(option => option.ManaCost.ToBraceString()).Should().BeEquivalentTo("{4}{R}", "{6}{R}");
            var actions = PriorityLegalActions.Build(context, game.Services.Effects);
            actions.CastOptions!.Where(option => option.CardInstanceId == commander.InstanceId)
                .Select(option => option.ManaCost).Should().BeEquivalentTo("{4}{R}", "{6}{R}");
            AssertStandingFace();
        }

        void AssertProposedFace(PaymentRequest payment)
        {
            Stats(marwyn).Should().Be((6, 6));
            payment.Mana.ToBraceString().Should().Be("{6}{R}");
            payment.AutoPayAvailable.Should().BeTrue();
            var proposed = game.Services.Stack.BeingCast.Should().ContainSingle().Which;
            game.Game.Commanders.Of(proposed.Card).Should().Be(game.Game.Commanders.Of(commander));
            proposed.Caster.Should().BeSameAs(you);
            Majik.Core.Rules.SpellManaValue.Of(proposed).Should().Be(5);
        }
    }

    [Fact]
    public async Task TheCanceledAndRetriedCommanderFacePaymentReplays()
    {
        static LiveTable Position()
        {
            var table = LiveTable.CreateCommander(new(Battlefield: [Armor, "Mountain"]), "Birgi, God of Storytelling",
                new(Battlefield: ["Marwyn, the Nurturer"]), Opponent);
            var facade = table.Facade;
            var commander = facade.Alice.Zones.Command.CardsView.Single();
            facade.Game.Commanders.NoteCastFromCommandZone(commander, facade.Alice);
            var marwyn = (Permanent)table.In(facade.Bob, ZoneType.Battlefield, "Marwyn, the Nurturer");
            facade.Game.Services.Effects.Register(ControlEffects.Gain(marwyn, facade.Alice));
            ((Permanent)table.In(facade.Alice, ZoneType.Battlefield, Armor)).AttachTo(marwyn);
            table.KeepOpeningHands = true;
            return table;
        }

        var table = Position();
        using var facade = table.Facade;
        var commander = table.Alice.Zones.Command.CardsView.Single();
        var marwyn = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Marwyn, the Nurturer");
        var mountain = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Mountain");
        var asks = 0;
        table.ManaAnswer = prompt =>
        {
            var quote = Assert.IsType<ManaPaymentViewDto>(prompt.ManaPayment);
            quote.AutoPayAvailable.Should().BeTrue();
            Stats(marwyn).Should().Be((6, 6));
            return ++asks == 1 ? new CancelCastCommand() : new ChooseManaCommand([], Plan: quote.Proposal);
        };
        GameSnapshot? saved = null;
        GameCommand? CastBack()
        {
            Stats(marwyn).Should().Be((4, 4));
            marwyn.IsTapped.Should().BeFalse();
            mountain.IsTapped.Should().BeFalse();
            return new CastSpellCommand(commander.InstanceId, [], null, null, CastOptions.BackFaceId);
        }
        await table.RunAsync(table.InMain(CastBack, CastBack, () =>
        {
            saved = facade.SaveSnapshot();
            return null;
        }));
        table.Problems.Should().BeEmpty();
        asks.Should().Be(2);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(saved)))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var battlefield = replay.Alice.Zones.Battlefield.CardsView;
        var copiedMarwyn = battlefield.OfType<Permanent>().Single(card => card.Name == "Marwyn, the Nurturer");
        Stats(copiedMarwyn).Should().Be((6, 6));
        copiedMarwyn.IsTapped.Should().BeTrue();
        ((Permanent)battlefield.Single(card => card.Name == "Mountain")).IsTapped.Should().BeTrue();
        var replayedCommander = battlefield.OfType<Card>().Single(card => card.Name == "Harnfel, Horn of Bounty");
        replay.Game.Commanders.IsCommander(replayedCommander).Should().BeTrue();
        replayedCommander.TotalManaSpentThisCast.Should().Be(7);
        replay.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(ZoneType.Hand, 3, false)]
    [InlineData(ZoneType.Command, 3, false)]
    [InlineData(ZoneType.Library, 3, false)]
    [InlineData(ZoneType.Library, 0, false)]
    [InlineData(ZoneType.Command, 3, true)]
    [InlineData(ZoneType.Library, 3, true)]
    public async Task AProposedCommanderUsesAnnouncedXThroughPayment(ZoneType from, int x, bool cancel)
    {
        using var game = new TestGame(new(Commanders: ["The Goose Mother"]), new(Commanders: [Opponent]),
            format: GameFormat.Commander);
        var player = game.Alice;
        var commander = game.CommandersOf(player).Single();
        if (from != ZoneType.Command) game.Place(player, commander, from);
        var host = Put(game, player, Bears);
        Attach(game, player, host);
        if (from == ZoneType.Library)
        {
            Put(game, player, "Augur of Autumn");
            Put(game, player, "Memnite");
        }

        var lands = new[] { Put(game, player, "Island"), Put(game, player, "Forest"),
            Put(game, player, "Forest"), Put(game, player, "Forest"), Put(game, player, "Forest") };
        Stats(host).Should().Be((4, 4)); // Warm the live layer cache before announcing.
        var observed = new List<((int, int) Live, (int?, int?) Visible, (int?, int?) Layers, int? ManaValue, int Commanders)>();
        game.Script(player).QueueX(x);
        game.Script(player).QueueMana(payment =>
        {
            var snapshot = StateSnapshotter.Snapshot(Guid.Empty, 1, StepStateType.PreCombatMain, player,
                game.Players, game.Services.Stack, viewer: player);
            var visible = snapshot.Players.Single(seat => seat.Id == player.Id)
                .Battlefield.Cards.Single(card => card.InstanceId == host.InstanceId);
            var stack = snapshot.Stack.Single(entry => entry.IsBeingCast);
            var layers = Majik.Core.Layers.Legacy.LegacyBoard.Capture(game.Game).Compute()[host.Ref];
            observed.Add((Stats(host), (visible.Power, visible.Toughness), (layers.Power, layers.Toughness),
                stack.Card?.ManaValue, game.Game.CommanderCardsOf(player).Count));
            return cancel ? PaymentAnswer.Cancelled : payment.AnswerFrom(lands.Take(2 + x).ToArray());
        });

        if (cancel)
        {
            await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(player, commander));
            commander.Zone.Should().Be(from);
            game.Services.Stack.BeingCast.Should().BeEmpty();
            Stats(host).Should().Be((4, 4));
            game.Game.CommanderCardsOf(player).Should().Equal(commander);
            var layers = Majik.Core.Layers.Legacy.LegacyBoard.Capture(game.Game).Compute()[host.Ref];
            (layers.Power, layers.Toughness).Should().Be(((int?)4, (int?)4));
            lands.Should().OnlyContain(land => !land.IsTapped);
        }
        else
        {
            (await game.CastAsync(player, commander)).Should().BeTrue();
            commander.Zone.Should().Be(ZoneType.Stack);
            Stats(host).Should().Be((4 + x, 4 + x));
            await game.ResolveAsync();
            Stats(host).Should().Be((4, 4));
        }

        observed.Should().ContainSingle().Which.Should().Be(((4 + x, 4 + x),
            ((int?)(4 + x), (int?)(4 + x)), ((int?)(4 + x), (int?)(4 + x)), 2 + x, 1));
    }

    [Fact]
    public void ACommanderExiledFaceDownHasNoManaCostEvenWhenItsOwnerMayLook()
    {
        using var game = Partners();
        var high = game.CommandersOf(game.Alice).Single(card => card.Name == HighPartner);
        game.Place(game.Alice, high, ZoneType.Library);
        var host = Put(game, game.Alice, Bears);
        Attach(game, game.Alice, host);
        Stats(host).Should().Be((8, 8));

        game.Services.Zones.ExileFaceDown(high, ZoneType.Library, [game.Alice], game.Alice);
        high.IsExiledFaceDown.Should().BeTrue();
        Stats(host).Should().Be((6, 6));
        Majik.Core.Layers.Legacy.LegacyBoard.Capture(game.Game).Compute()[host.Ref].Power.Should().Be(6);
        var snapshot = StateSnapshotter.Snapshot(Guid.Empty, 1, StepStateType.PreCombatMain, game.Alice,
            game.Players, game.Services.Stack, viewer: game.Bob);
        var hidden = snapshot.Players.Single(player => player.Id == game.Alice.Id).Exile.Cards.Should().ContainSingle().Which;
        hidden.Name.Should().NotBe(high.Name);
        hidden.ManaCost.Should().BeEmpty();
    }

    [Fact]
    public async Task AFaceUpCastFromFaceDownExilePricesTheProposedCommander()
    {
        using var game = new TestGame(new(Commanders: [Ghalta]), new(Commanders: [Opponent]),
            format: GameFormat.Commander, playersGame: true);
        var you = game.Alice;
        game.SetTurn(you);
        var commander = (Card)game.CommandersOf(you).Single();
        game.Place(you, commander, ZoneType.Library);
        game.Services.Zones.ExileFaceDown(commander, ZoneType.Library, [you], you);
        game.Script(you).QueueYesNo(false);
        await game.ResolveAsync();
        commander.GrantRuntimeExileCast(you, PermittedCastPrice.ItsManaCost);
        var host = Put(game, you, Bears);
        Attach(game, you, host);
        var forests = new[] { Put(game, you, "Forest"), Put(game, you, "Forest") };
        var context = game.Context(you);

        var option = AssertOfferAndHiddenState();
        var cast = new PriorityAction.CastSpell(commander, [], AlternativeCost: option.Alternative);
        game.Script(you).QueueMana(payment =>
        {
            AssertProposedPayment(payment);
            return PaymentAnswer.Cancelled;
        });
        await Assert.ThrowsAsync<CastCancelledException>(() => game.ActAsync(you, cast));
        forests.Should().OnlyContain(forest => !forest.IsTapped);
        game.Services.Stack.BeingCast.Should().BeEmpty();
        AssertOfferAndHiddenState();

        game.Script(you).QueueMana(payment =>
        {
            AssertProposedPayment(payment);
            return payment.AnswerFrom(forests);
        });
        (await game.ActAsync(you, cast)).Should().BeTrue();
        commander.Zone.Should().Be(ZoneType.Stack);
        forests.Should().OnlyContain(forest => forest.IsTapped);
        Stats(host).Should().Be((14, 14));

        CastOption AssertOfferAndHiddenState()
        {
            var candidate = Assert.Single(CastOptions.Candidates(you, context), option => option.Card == commander);
            candidate.ManaCost.ToBraceString().Should().Be("{G}{G}");
            var actions = PriorityLegalActions.Build(context, game.Services.Effects);
            var offered = Assert.Single(actions.CastOptions ?? [], option => option.CardInstanceId == commander.InstanceId);
            offered.ManaCost.Should().Be("{G}{G}");
            commander.IsExiledFaceDown.Should().BeTrue();
            Stats(host).Should().Be((2, 2));
            LayerShadow.Compare(game.Game).Should().BeEmpty();
            var snapshot = StateSnapshotter.Snapshot(Guid.Empty, 1, StepStateType.PreCombatMain, you,
                game.Players, game.Services.Stack, viewer: game.Bob);
            var hidden = snapshot.Players.Single(player => player.Id == you.Id).Exile.Cards.Should().ContainSingle().Which;
            hidden.Name.Should().NotBe(Ghalta);
            hidden.ManaCost.Should().BeEmpty();
            return candidate;
        }

        void AssertProposedPayment(PaymentRequest payment)
        {
            payment.Mana.ToBraceString().Should().Be("{G}{G}");
            payment.AutoPayAvailable.Should().BeTrue();
            Stats(host).Should().Be((14, 14));
            LayerShadow.Compare(game.Game).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task AHideawayCastCountsTheProposedCommanderAgainstTheTax()
    {
        using var game = new TestGame(new(Commanders: [Ghalta]), new(Commanders: [Opponent]),
            format: GameFormat.Commander, playersGame: true);
        var you = game.Alice;
        game.SetTurn(you);
        var commander = (Card)game.CommandersOf(you).Single();
        game.Place(you, commander, ZoneType.Library);
        game.Script(you).QueueFromRevealed(commander);
        game.Script(you).QueueYesNo(false);
        var hollow = (Permanent)game.Enter(you, "Howltooth Hollow");
        await game.ResolveAsync();
        commander.IsExiledFaceDown.Should().BeTrue();
        hollow.Untap();
        var host = Put(game, you, "Ornithopter");
        Attach(game, you, host);
        Put(game, game.Bob, "Sphere of Resistance");
        Stats(host).Should().Be((0, 2));
        game.Script(you).QueueYesNo(true);
        game.AddMana(you, "B");

        var play = Assert.Single(hollow.Abilities.OfType<ActivatedAbility>(), ability => ability is not IManaAbility);
        (await game.ActivateAsync(you, play)).Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();

        commander.Zone.Should().Be(ZoneType.Battlefield);
        commander.IsExiledFaceDown.Should().BeFalse();
        Stats(host).Should().Be((12, 14));
        game.Script(you).YesNoAsked.Should().Contain(prompt => prompt.Contains($"Play {Ghalta}", StringComparison.Ordinal));
    }

    [Fact]
    public void CopyingTheCommanderChangesItsValueAndChangingEquipmentControlChangesWhoseValueIsRead()
    {
        using var game = Partners();
        var high = (Permanent)game.CommandersOf(game.Alice).Single(card => card.Name == HighPartner);
        game.Place(game.Alice, high);
        var host = Put(game, game.Alice, Bears);
        var armor = Attach(game, game.Alice, host);
        var bigger = Put(game, game.Bob, "Darksteel Colossus");
        var smaller = Put(game, game.Bob, Bears);
        Stats(host).Should().Be((8, 8));
        var effects = game.Services.Effects;
        var highCopy = CopyEffects.RegisterCopy(effects, high, bigger);
        Stats(host).Should().Be((13, 13));
        var lowCopy = CopyEffects.RegisterCopy(effects, high, smaller);
        Stats(host).Should().Be((6, 6), "the other commander now has the greater mana value");
        effects.Unregister(lowCopy);
        Stats(host).Should().Be((13, 13));
        effects.Unregister(highCopy);

        var stolenArmor = ControlEffects.Gain(armor, game.Bob);
        effects.Register(stolenArmor);
        armor.AttachedTo.Should().BeSameAs(host);
        host.Controller.Should().BeSameAs(game.Alice);
        Stats(host).Should().Be((3, 3), "the Equipment now reads its new controller's commander");
        effects.Unregister(stolenArmor);
        Stats(host).Should().Be((8, 8));
    }

    [Fact]
    public async Task LosingTheAbilityAndLeavingStopTheBonusWhileACopyReadsItsOwnController()
    {
        using var game = Partners();
        var host = Put(game, game.Alice, Bears);
        var armor = Attach(game, game.Alice, host);
        var other = Put(game, game.Bob, Bears);
        var copy = Put(game, game.Bob, "Mind Stone");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, armor);
        copy.AttachTo(other);
        Stats(host).Should().Be((8, 8));
        Stats(other).Should().Be((3, 3));
        var loss = AbilityEffects.LoseAll(armor);
        game.Services.Effects.Register(loss);
        armor.AttachedTo.Should().BeSameAs(host);
        Stats(host).Should().Be((2, 2));
        Stats(other).Should().Be((3, 3));
        game.Services.Effects.Unregister(loss);
        Stats(host).Should().Be((8, 8));
        game.Leave(armor, ZoneType.Exile);
        await game.ResolveAsync();
        Stats(host).Should().Be((2, 2));
        Stats(other).Should().Be((3, 3));
    }

    [Fact]
    public async Task OutsideCommanderTheGermGetsNoBonusAndDies()
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var armor = (Permanent)await game.EnterAsync(game.Alice, Armor);
        await game.ResolveAsync();
        var germ = EquipmentEntryInAGameTests.GermEntries(moves).Should().ContainSingle().Which.Card;
        game.Alice.Zones.Battlefield.CardsView.Should().NotContain(germ);
        moves.Should().ContainSingle(move => ReferenceEquals(move.Card, germ) && move.ToZone == ZoneType.Graveyard);
        armor.AttachedTo.Should().BeNull();
        armor.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AStackedLivingWeaponFiringCanResolveAgainstTheForksOwnHiddenCommander()
    {
        using var game = Partners();
        game.SetTurn(game.Alice);
        var high = game.CommandersOf(game.Alice).Single(card => card.Name == HighPartner);
        game.Place(game.Alice, high, ZoneType.Library);
        var armor = (Permanent)await game.EnterAsync(game.Alice, Armor);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var forkArmor = (Permanent)fork.State.CardMap[armor.InstanceId];
        using (fork.Driver.Open())
        {
            var forkController = forkArmor.Controller.Should().BeOfType<Player>().Which;
            var forkCommander = (Card)fork.State.CardMap[high.InstanceId];
            fork.Game.CommanderCardsOf(forkController).Should().Contain(forkCommander);
            Quantity.YourGreatestCommanderManaValue.In(forkArmor).Should().Be(6);
            fork.Game.Services.Effects.RegisteredEffects.OfType<IDefinedEffect>()
                .Should().ContainSingle(effect => ReferenceEquals(effect.Anchor, forkArmor));
            await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            var forkGerm = forkArmor.AttachedTo.Should().BeOfType<Creature>().Which;
            forkGerm.ActiveEffects.Should().BeSameAs(fork.Game.Services.Effects);
            Stats(forkGerm).Should().Be((6, 6));
        }
        armor.AttachedTo.Should().BeNull();
        await game.ResolveAsync();
        Stats(armor.AttachedTo.Should().BeOfType<Creature>().Which).Should().Be((6, 6));
    }

    [Theory]
    [InlineData("Equipped creature gets +X/+0, where X is the greatest mana value among your commanders.")]
    [InlineData("Equipped creature gets +X/+X, where X is the total mana value among your commanders.")]
    [InlineData("Equipped creature gets +X/+X, where X is the greatest mana value among your opponents' commanders.")]
    [InlineData("When this Equipment enters, it gains “" + Bonus + "”")]
    public void TheReaderRequiresTheExactUnconditionalEquipmentLine(string text)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Artifact — Equipment", OracleText = text };
        new EquippedCommanderManaValueFamily().Read(row, text).Should().BeNull();
    }

    private static async Task<Creature> CastAndAttach(TestGame game, Player you, Permanent armor, int size)
    {
        var moves = game.Record<CardMovedEvent>();
        var atEntry = new List<((int Power, int Toughness) Stats, Permanent? Attachment)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Creature { IsToken: true } germ && germ.HasSubtype(CardSubtype.Germ))
                atEntry.Add((Stats(germ), armor.AttachedTo));
        });
        game.AddMana(you, "2GG");
        (await game.CastAsync(you, armor)).Should().BeTrue();
        armor.Zone.Should().Be(ZoneType.Stack);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(you));
        armor.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Triggers.PendingCount.Should().Be(1);
        EquipmentEntryInAGameTests.GermEntries(moves).Should().BeEmpty();
        await game.ResolveAsync();
        atEntry.Should().ContainSingle().Which.Should().Be(((0, 0), null));
        var bearer = (Creature)EquipmentEntryInAGameTests.GermEntries(moves).Should().ContainSingle().Which.Card;
        EquipmentEntryInAGameTests.AssertGerm(bearer);
        EquipmentEntryInAGameTests.AssertAttached(armor, bearer);
        Stats(bearer).Should().Be((size, size));
        you.ManaPool.IsEmpty.Should().BeTrue();
        return bearer;
    }

    private static TestGame Partners(string opponent = Opponent) =>
        new(new(Commanders: [LowPartner, HighPartner]), new(Commanders: [opponent]), format: GameFormat.Commander);

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static Permanent Attach(TestGame game, Player player, Permanent host)
    {
        var armor = Put(game, player, Armor);
        armor.AttachTo(host);
        return armor;
    }

    private static (int Power, int Toughness) Stats(Permanent creature) =>
        (creature.GetEffectivePower(), creature.GetEffectiveToughness());
}
