using System.Globalization;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ResolvingCastFromSetTests
{
    private const ResolvingSpellKinds Spells = ResolvingSpellKinds.Instant | ResolvingSpellKinds.Sorcery;

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task TypeAndValueBelongToTheSameWayToCast(int seats, bool chooseBack)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var front = Put(game, Modal(game, LifeSpell("Eligible front", 5), Creature("Wrong back type", 1)));
        var back = Put(game, Modal(game, Creature("Wrong front type", 1), LifeSpell("Eligible back", 5)));
        var crossing = Put(game, Modal(game, Creature("Cheap creature", 1), LifeSpell("Expensive instant", 6)));
        var land = game.Place(you, "Mountain", ZoneType.Library);
        var counter = game.Place(you, "Essence Scatter", ZoneType.Library);
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var watcher = game.Place(you, "Guttersnipe");
        var selected = chooseBack ? back : front;

        game.Script(you).QueueLibraryPick(eligible =>
        {
            Assert.Equal<ICard>([front, back], eligible);
            Assert.All(game.Players.Skip(1), viewer =>
                Assert.All(new[] { front, back, crossing, land, counter },
                    card => Assert.False(SeatCardView.Of(viewer, card).MayKnowFace)));
            return selected;
        });
        var checkedOrder = false;
        await Enter(game, new LookAndOffer(EffectCast.WithoutPayingUpTo(5).OfKinds(Spells),
            After: (context, madeCast) =>
            {
                Assert.True(madeCast);
                Assert.IsType<TriggeredAbility>(game.Services.Stack.CurrentlyResolving);
                Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
                Assert.Contains(game.Services.Triggers.WaitingOrDelayed, trigger => trigger.Source == watcher);
                checkedOrder = true;
            }));
        await game.ResolveAsync();

        Assert.True(checkedOrder);
        Assert.Empty(reveals);
        var announced = Assert.Single(casts);
        Assert.Equal(5, announced.AnnouncedManaValue);
        Assert.Equal(23, you.LifeTotal);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, selected.Zone);
        Assert.All(new[] { front, back, crossing, land, counter }.Where(card => card != selected),
            card => Assert.Equal(ZoneType.Library, card.Zone));
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    [InlineData(null, true)]
    [InlineData(-1, false)]
    public async Task StrictAndUnboundedOffersKeepTheirKindFilter(int? below, bool eligible)
    {
        using var game = new TestGame();
        var card = Put(game, (Card)DefinitionBuild.Build(LifeSpell("Five-value instant", 5), game.Alice));
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueLibraryPick(options => Assert.Single(options));

        await Enter(game, new LookAndOffer(EffectCast.WithoutPaying(below).OfKinds(Spells)));
        await game.ResolveAsync();

        Assert.Equal(eligible ? 1 : 0, game.Script(game.Alice).LibraryPicksSeen.Count);
        Assert.Equal(eligible ? ZoneType.Graveyard : ZoneType.Library, card.Zone);
        Assert.Equal(eligible ? 1 : 0, casts.Count);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task APrivateAttemptPaysTheTaxAndOnlyTheCompletedCastBecomesPublic(int seats, bool acceptPayment)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var hit = game.Place(you, "Lightning Bolt", ZoneType.Library);
        var petal = game.Place(you, "Lotus Petal");
        game.Place(game.Players[^1], "Thalia, Guardian of Thraben");
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var reversals = game.Record<CastReversedEvent>();
        game.Script(you).QueueLibraryPick(options => Assert.Single(options));
        game.Script(you).QueueTargets([game.Bob]);
        var asked = false;
        game.Script(you).QueueMana(request =>
        {
            asked = true;
            Assert.All(game.Players, viewer =>
            {
                var state = StateSnapshotter.Snapshot(Guid.Empty, 1, phase: null, you, game.Players, game.Services.Stack, viewer);
                Assert.Equal(viewer == you, state.Stack.Any(entry => entry.IsBeingCast && entry.Card?.Name == hit.Name));
            });
            return acceptPayment ? request.AnswerFrom([petal]) : PaymentAnswer.Cancelled;
        });

        await Enter(game, new LookAndOffer(EffectCast.WithoutPaying().OfKinds(Spells)));
        await game.ResolveAsync();

        Assert.True(asked);
        Assert.Empty(reveals);
        Assert.Empty(reversals);
        Assert.Equal(acceptPayment ? ZoneType.Graveyard : ZoneType.Battlefield, petal.Zone);
        Assert.Equal(acceptPayment ? 17 : 20, game.Bob.LifeTotal);
        if (acceptPayment)
            Assert.Equal(1, Assert.IsType<Majik.Core.Spells.Spell>(Assert.Single(casts).Spell).ManaSpent.Total);
        else
            Assert.Empty(casts);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ARestrictionFromAnotherSeatLeavesTheWholeLookForTheContainingEffect(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(game.Players[^1], "Drannith Magistrate");
        var first = game.Place(you, "Lightning Bolt", ZoneType.Library);
        var second = game.Place(you, "Mountain", ZoneType.Library);
        var before = you.Zones.Library.CardsView.Cast<Card>().Select(card => card.Ref).ToArray();
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();

        await Enter(game, new LookAndOffer(EffectCast.WithoutPaying()));
        await game.ResolveAsync();

        Assert.Empty(game.Script(you).LibraryPicksSeen);
        Assert.Empty(casts);
        Assert.Empty(reveals);
        Assert.All(before, reference => Assert.Null(game.Game.TryGet(reference)));
        Assert.Contains(first, you.Zones.Library.CardsView);
        Assert.Contains(second, you.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AShuffleOrLeaveAndReturnInvalidatesThePrivatePick(bool shuffle)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var hit = game.Place(you, "Lightning Bolt", ZoneType.Library);
        game.Place(you, "Mountain", ZoneType.Library);
        var original = hit.Ref;
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(you).QueueLibraryPick(eligible =>
        {
            if (shuffle)
                LibraryShuffle.ShuffleLibrary(you, "fixture shuffle");
            else
            {
                game.Services.Zones.MoveCard(hit, ZoneType.Library, ZoneType.Hand);
                game.Services.Zones.MoveCard(hit, ZoneType.Hand, ZoneType.Library);
            }
            return Assert.Single(eligible);
        });

        await Enter(game, new LookAndOffer(EffectCast.WithoutPaying()));
        await game.ResolveAsync();

        Assert.Empty(casts);
        Assert.Empty(reveals);
        Assert.Equal(ZoneType.Library, hit.Zone);
        Assert.Equal(original.Incarnation + (shuffle ? 1 : 2), hit.Ref.Incarnation);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(70)]
    [InlineData(700)]
    public async Task ItOffersEachOriginalObjectOnceEvenWithTwoLegalWays(int count)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var front = Creature("Fixture adventurer", 2);
        var inset = LifeSpell("Fixture adventure", 2);
        var definition = CardDefinition.Adventurer(front.Name, front, inset);
        for (var i = 0; i < count; i++) Put(game, (Card)DefinitionBuild.Build(definition, you));
        var looked = you.Zones.Library.CardsView.ToArray();
        var casts = game.Record<SpellCastEvent>();
        game.Script(you).QueueLibraryPick(eligible =>
        {
            Assert.Equal(looked, eligible);
            return null;
        });

        await Enter(game, new LookAndOffer(EffectCast.WithoutPayingUpTo(int.MaxValue), Count: count));
        await game.ResolveAsync();

        Assert.Single(game.Script(you).LibraryPicksSeen);
        Assert.Empty(casts);
        Assert.Equal(count, you.Zones.Library.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AContainingInstructionCanMoveItsSurvivorsToTheGraveyard(bool cast)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var hit = game.Place(you, "Lightning Bolt", ZoneType.Library);
        var rest = game.Place(you, "Island", ZoneType.Library);
        var casts = game.Record<SpellCastEvent>();
        game.Script(you).QueueLibraryPick(eligible => cast ? Assert.Single(eligible) : null);
        game.Script(you).QueueTargets([game.Bob]);

        await Enter(game, new LookAndOffer(EffectCast.WithoutPaying(), Rest: ZoneType.Graveyard));
        await game.ResolveAsync();

        Assert.Equal(cast ? 1 : 0, casts.Count);
        Assert.Equal(ZoneType.Graveyard, hit.Zone);
        Assert.Equal(ZoneType.Graveyard, rest.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsJudgeTheLegalWayOrDecline(bool shippedBot, bool useful)
    {
        using var game = new TestGame();
        var you = game.Alice;
        IPlayerAgent bot = shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var card = useful ? Put(game, Modal(game, Creature("Wrong front type", 1), LifeSpell("Useful back", 2)))
            : game.Place(you, "Blaze", ZoneType.Library);
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();

        await Enter(game, new LookAndOffer(EffectCast.WithoutPayingUpTo(5).OfKinds(Spells)));
        await game.ResolveAsync();

        Assert.Empty(reveals);
        Assert.Equal(useful ? 1 : 0, casts.Count);
        Assert.Equal(useful ? ZoneType.Graveyard : ZoneType.Library, card.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ABotDeclinesASpellThatCouldOnlyHarmItsOwnSide(bool shippedBot, bool revealed)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetAgent(you, shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent());
        var own = game.Place(you, "Grizzly Bears");
        var harmful = game.Place(you, "Murder", ZoneType.Library);
        var casts = game.Record<SpellCastEvent>();

        await Enter(game, new LookAndOffer(EffectCast.WithoutPayingUpTo(5).OfKinds(Spells), Revealed: revealed));
        await game.ResolveAsync();

        Assert.Empty(casts);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(ZoneType.Library, harmful.Zone);
    }

    // The creature of an adventurer is outside a kind its adventure meets; a split card's halves are judged apart, never together.
    [Theory]
    [InlineData("Bonecrusher Giant", 2, 2)]
    [InlineData("Bonecrusher Giant", 1, null)]
    [InlineData("Wear // Tear", 1, 1)]
    [InlineData("Wear // Tear", 0, null)]
    public async Task AnAdventureOrASplitHalfIsJudgedAsTheSpellItWouldBe(string name, int maximum, int? castFor)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, name, ZoneType.Library);
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, "Sol Ring");
        var casts = game.Record<SpellCastEvent>();
        game.Script(you).QueueLibraryPick(eligible => Assert.Single(eligible));
        game.Script(you).QueueTargets([name == "Bonecrusher Giant" ? game.Bob : enchantment]);

        await Enter(game, new LookAndOffer(EffectCast.WithoutPayingUpTo(maximum).OfKinds(Spells)));
        await game.ResolveAsync();

        Assert.Equal(castFor is null ? 0 : 1, game.Script(you).LibraryPicksSeen.Count);
        Assert.Equal(castFor is { } value ? [value] : [], casts.Select(cast => cast.AnnouncedManaValue));
        if (castFor is null) Assert.Equal(ZoneType.Library, card.Zone);
    }

    private static Card Put(TestGame game, Card card) => game.Place(game.Alice, card, ZoneType.Library);

    private static CardDefinition LifeSpell(string name, int cost) =>
        CardDefinition.Instant(name, Cost(cost)).Spell(_ => { }, new EffectDef.GainLife(QuantityDef.Of(3))).Build();

    private static CardDefinition Creature(string name, int cost) => CardDefinition.Creature(name, Cost(cost), 2, 2).Build();

    private static string Cost(int cost) => "{" + cost.ToString(CultureInfo.InvariantCulture) + "}";

    internal static Card Modal(TestGame game, CardDefinition front, CardDefinition back, Player? owner = null)
    {
        var frontName = front.Name;
        var backName = back.Name;
        var definition = new CardDefinition(frontName + " // " + backName, Layout.ModalDfc, Seq.Of(front.Faces[0], back.Faces[0]));
        var card = (Card)DefinitionBuild.Build(definition, owner ?? game.Alice);
        var printed = back.Faces[0].Printed;
        var choice = back.Faces[0].Spell is { } spell
            ? MdfcFace.Spell(backName, printed.ManaCost, [.. printed.Types], BuildBack,
                (owner, _, _, _) => spell.ToSpellDefinition(null, backName, printed.ManaCost, owner))
            : MdfcFace.Permanent(backName, printed.ManaCost, [.. printed.Types], [], BuildBack,
                static (_, _, _, _) => SpellDefinition.Of());
        card.MdfcState = new MdfcState(frontName, backName, choice);
        return card;

        ICard BuildBack(Player owner)
        {
            var face = (Card)DefinitionBuild.Build(back, owner);
            face.MdfcState = new MdfcState(frontName, backName);
            face.MdfcState.TurnBackFaceUpToEnter();
            return face;
        }
    }

    private sealed record LookAndOffer(EffectCast Price, int Count = 7, Action<EffectContext, bool>? After = null,
        ZoneType Rest = ZoneType.Library, bool Revealed = false) : EffectDef
    {
        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var looked = you.Zones.Library.CardsView.Take(Count).ToArray();
            using var showing = RevealAndChoose.ShowLibraryCards(you, looked, context.SourceName, reveals: Revealed);
            var cast = await new ResolvingCastOffer(you, Price)
                .FromLibraryAsync(context.Resolution, looked, showing, revealed: Revealed).ConfigureAwait(false);
            if (Rest == ZoneType.Library) LibraryBottom.PutInRandomOrder(you, looked, showing);
            else if (!you.HasLost)
                await ZoneServiceRegistry.Get(you)!.MoveCardsToAsync(
                    looked.Where(showing.Shows).Select(card => new ZoneMove(card, Rest, you)).ToArray(), context.Resolution)
                    .ConfigureAwait(false);
            After?.Invoke(context, cast);
        }
    }
}
