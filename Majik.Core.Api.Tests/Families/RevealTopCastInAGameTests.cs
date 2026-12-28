using Majik.Bot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RevealTopCastInAGameTests
{
    internal const string Spock = "Commander Spock";
    internal const string Rashmi = "Rashmi, Eternities Crafter";
    internal const string Yennett = "Yennett, Cryptic Sovereign";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntryDrawsExactlyTheRevealedCardWhenTheSpellIsTooExpensive(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Grizzly Bears"]));
        var you = game.Alice;
        var original = you.Zones.Library.CardsView[0];
        var next = you.Zones.Library.CardsView[1];
        game.Place(you, "Forest");
        game.Place(you, "Forest");
        game.Place(game.Bob, "Island");
        game.Script(you).QueueFromRevealed((_, _) => throw new InvalidOperationException("The spell should be over the limit."));
        var draws = game.Record<CardDrawnEvent>();

        game.Enter(you, Spock);
        await game.ResolveAsync();

        Assert.Same(original, Assert.Single(you.Zones.Hand.CardsView));
        Assert.Same(next, Assert.Single(you.Zones.Library.CardsView));
        Assert.Same(original, Assert.Single(draws).Card);
    }

    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(4, 100, true)]
    [InlineData(2, 1, false)]
    [InlineData(4, 100, false)]
    public async Task InclusiveLimitAndDeclineKeepTheTwoSameNamedObjectsSeparate(int seats, int forests, bool cast)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Grizzly Bears"]));
        var you = game.Alice;
        var first = you.Zones.Library.CardsView[0];
        var next = you.Zones.Library.CardsView[1];
        for (var i = 0; i < forests; i++) game.Place(you, "Forest");
        game.Place(you, "Island");
        var casts = game.Record<SpellCastEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(you).QueueFromRevealed((shown, eligible) =>
        {
            Assert.Same(first, Assert.Single(shown));
            Assert.Same(first, Assert.Single(eligible));
            Assert.All(game.Players, viewer =>
            {
                Assert.True(SeatCardView.Of(viewer, first).MayKnowFace);
                Assert.False(SeatCardView.Of(viewer, next).MayKnowFace);
            });
            return cast ? first : null;
        });

        game.SetTurn(game.Bob, StepStateType.BeginningOfCombat);
        game.Enter(you, Spock);
        await game.ResolveAsync();

        Assert.Same(first, Assert.Single(reveals).Card);
        Assert.Same(next, Assert.Single(you.Zones.Library.CardsView));
        if (cast)
        {
            Assert.Equal(2, Assert.Single(casts).AnnouncedManaValue);
            Assert.Equal(ZoneType.Battlefield, first.Zone);
            Assert.Empty(draws);
        }
        else
        {
            Assert.Empty(casts);
            Assert.Same(first, Assert.Single(draws).Card);
        }
    }

    [Theory]
    [InlineData(2, "Bonecrusher Giant", 2, 2)]
    [InlineData(4, "Wear // Tear", 1, 1)]
    [InlineData(2, "Blaze", 1, 1)]
    [InlineData(4, "Bala Ged Recovery // Bala Ged Sanctuary", 2, null)]
    [InlineData(2, "Birgi, God of Storytelling // Harnfel, Horn of Bounty", 3, 3)]
    [InlineData(4, "Birgi, God of Storytelling // Harnfel, Horn of Bounty", 5, 5)]
    [SecondEffectCase]
    public async Task ProposedSpellFaceAndXDecideTheCast(int seats, string name, int lands, int? value)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: [name, "Island"]));
        var you = game.Alice;
        var hit = you.Zones.Library.CardsView[0];
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, "Sol Ring");
        foreach (var land in new[] { "Mountain", "Island", "Forest", "Swamp", "Plains" }.Take(lands)) game.Place(you, land);
        if (lands == 5) game.Script(you).QueueMode(1);
        var casts = game.Record<SpellCastEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Script(you).QueueTargets([name == "Wear // Tear" ? enchantment : game.Bob]);
        game.Enter(you, Spock);
        await game.ResolveAsync();

        if (value is null)
        {
            Assert.Empty(casts);
            Assert.Same(hit, Assert.Single(draws).Card);
        }
        else
        {
            Assert.Equal(value, Assert.Single(casts).AnnouncedManaValue);
            Assert.Empty(draws);
        }
    }

    [Theory]
    [InlineData(2, "put")]
    [InlineData(4, "put")]
    [InlineData(2, "decline")]
    [InlineData(4, "redirect")]
    [SecondEffectCase]
    public async Task TappedLandEntryDoesNotUseALandPlayAndOnlyAnUnmovedCardIsDrawn(int seats, string choice)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Forest", "Forest"]));
        var you = game.Alice;
        var land = Assert.IsAssignableFrom<Permanent>(you.Zones.Library.CardsView[0]);
        var next = you.Zones.Library.CardsView[1];
        var cobra = game.Place(you, "Lotus Cobra");
        var draws = game.Record<CardDrawnEvent>();
        game.Script(you).QueueFromRevealed(choice == "decline" ? null : land);
        if (choice == "redirect")
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, land) && move.ToZone == ZoneType.Battlefield,
                (move, _) => move with { ToZone = ZoneType.Exile }));

        game.Enter(you, Spock);
        await game.ResolveAsync();

        Assert.Same(next, Assert.Single(you.Zones.Library.CardsView));
        Assert.Equal(0, game.Services.LandDrops.DropsUsedThisTurn(you));
        Assert.Contains(cobra, you.Zones.Battlefield.CardsView);
        Assert.Equal(choice == "put" ? 1 : 0, you.ManaPool.Total);
        Assert.Equal(choice switch { "put" => ZoneType.Battlefield, "decline" => ZoneType.Hand, _ => ZoneType.Exile }, land.Zone);
        if (choice == "put") Assert.True(land.IsTapped);
        if (choice == "decline") Assert.Same(land, Assert.Single(draws).Card);
        else Assert.Empty(draws);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ForbiddingOrCancellingTheCastLeavesItsDrawAvailable(int seats, bool tax)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Lightning Bolt", "Mountain"]));
        var you = game.Alice;
        ((Permanent)game.Place(you, "Mountain")).Tap();
        var card = you.Zones.Library.CardsView[0];
        var casts = game.Record<SpellCastEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var paid = false;
        if (tax)
        {
            game.Place(game.Bob, "Thalia, Guardian of Thraben");
            game.Place(you, "Lotus Petal");
            game.Script(you).QueueTargets([game.Bob]);
            game.Script(you).QueueMana(_ =>
            {
                paid = true;
                return PaymentAnswer.Cancelled;
            });
        }
        else
        {
            game.Place(game.Bob, "Drannith Magistrate");
            game.Script(you).QueueFromRevealed((_, _) => throw new InvalidOperationException("The cast is forbidden."));
        }

        game.Enter(you, Spock);
        await game.ResolveAsync();

        Assert.Equal(tax, paid);
        Assert.Same(card, Assert.Single(draws).Card);
        Assert.Empty(casts);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [SecondEffectCase]
    public async Task FallbackUsesAnOrdinaryDrawAndRequiresTheOriginalIncarnation(int seats, bool blink)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Lightning Bolt", "Lightning Bolt"]));
        var you = game.Alice;
        game.Place(you, "Mountain");
        var card = Assert.IsAssignableFrom<Card>(you.Zones.Library.CardsView[0]);
        var original = card.Ref;
        var replacements = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (draw, _) => draw.Player == you,
            (_, _) => { replacements++; return null; }));
        game.Script(you).QueueFromRevealed((_, _) =>
        {
            if (blink)
            {
                game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Hand);
                game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Library);
                you.Zones.Library.RemoveCard(card);
                you.Zones.Library.InsertCardAt(0, card);
            }
            return null;
        });

        game.Enter(you, Spock);
        await game.ResolveAsync();

        Assert.Same(card, you.Zones.Library.CardsView[0]);
        Assert.Equal(blink, card.Ref != original);
        Assert.Equal(blink ? 0 : 1, replacements);
        Assert.Empty(you.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EmptyLibraryNeitherRevealsNorDraws(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var draws = game.Record<CardDrawnEvent>();
        var reveals = game.Record<CardRevealedEvent>();

        game.Enter(game.Alice, Spock);
        await game.ResolveAsync();

        Assert.Empty(reveals);
        Assert.Empty(draws);
        Assert.False(game.Alice.HasLost);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ADrawForecastReadsOnlyItsControllersPublicLibraryCount(int cards)
    {
        using var game = new TestGame(new(Deck: cards == 0 ? [] : ["Grizzly Bears"]));
        var source = game.Place(game.Alice, Spock);
        var probe = new LibraryTakeProbe(game.Alice, source, 0, game.Context(game.Alice), [], DrawsOnly: true);
        var conditionalDraw = new EffectDef.RevealTopCast(RevealTopCastLimit.CountedMaximum, RevealTopCastFallback.DrawIfStillOnTop);
        var drawIfNotCast = new EffectDef.RevealTopCast(RevealTopCastLimit.OddCard, RevealTopCastFallback.DrawIfNotCast);
        var moveToHand = new EffectDef.RevealTopCast(RevealTopCastLimit.BelowTriggeringSpell, RevealTopCastFallback.PutIntoHandIfNotCast);

        Assert.Equal(cards, conditionalDraw.CardsTakenFromLibrary(probe, game.Alice));
        Assert.Equal(1, drawIfNotCast.CardsTakenFromLibrary(probe, game.Alice));
        Assert.Equal(0, moveToHand.CardsTakenFromLibrary(probe, game.Alice));
        Assert.Equal(0, drawIfNotCast.CardsTakenFromLibrary(probe, game.Bob));
    }

    [Fact]
    public async Task TheDepartedControllerOfAWaitingFiringRevealsNothing()
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(new(Deck: ["Forest"]), new(Deck: ["Mountain"]));
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Enter(game.Alice, Spock);
        Assert.True(game.Services.Triggers.PendingCount > 0);

        game.Game.Leave(game.Alice, LeaveReason.Conceded);
        await game.ResolveAsync();

        Assert.True(game.Alice.HasLost);
        Assert.Empty(reveals);
        Assert.Empty(draws);
        Assert.Single(game.Bob.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task RashmiUsesTheFirstCastsStrictBoundAndPlacesTheRevealedCardWithoutDrawing(int seats, bool below)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Mountain"]));
        var you = game.Alice;
        game.Place(you, Rashmi);
        var hit = you.Zones.Library.CardsView[0];
        var draws = game.Record<CardDrawnEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var casts = game.Record<SpellCastEvent>();

        var first = CastSpells.Hold(game, you, new(below ? "{3}" : "{2}", CardType.Instant, []));
        await CastSpells.Cast(game, you, first);
        await game.ResolveAsync();
        await CastSpells.Cast(game, you, CastSpells.Hold(game, you, new("{3}", CardType.Instant, [])));
        await game.ResolveAsync();

        Assert.Same(hit, Assert.Single(reveals).Card);
        Assert.Equal(below ? ZoneType.Battlefield : ZoneType.Hand, hit.Zone);
        Assert.Equal(below ? 3 : 2, casts.Count);
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData(2, "Wear // Tear", 2)]
    [InlineData(4, "Fire // Ice", null)]
    public async Task YennettChecksTheLibraryCardBeforeOfferingEitherHalf(int seats, string name, int? spellValue)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Hill Giant", name, "Mountain"]));
        var you = game.Alice;
        var hit = you.Zones.Library.CardsView[1];
        var target = game.Place(game.Bob, "Sol Ring");
        game.Place(game.Bob, "Glorious Anthem");
        var source = (Permanent)game.Place(you, Yennett);
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(you).QueueMode(0);
        game.Script(you).QueueTargets([target]);

        await new SelfAttackEventGame().Cause(game, you, source, "Whenever this creature attacks", () => _ => { });

        Assert.Same(hit, Assert.Single(reveals).Card);
        if (spellValue is { } value) Assert.Equal(value, Assert.Single(casts).AnnouncedManaValue);
        else
        {
            Assert.Empty(casts);
            Assert.Contains(hit, you.Zones.Hand.CardsView);
        }
    }

    [Theory]
    [InlineData(2, false, "Grizzly Bears", ZoneType.Battlefield)]
    [InlineData(4, true, "Grizzly Bears", ZoneType.Battlefield)]
    [InlineData(2, true, "Forest", ZoneType.Battlefield)]
    [InlineData(4, false, "Forest", ZoneType.Battlefield)]
    [InlineData(2, false, "Murder", ZoneType.Hand)]
    [InlineData(4, true, "Murder", ZoneType.Hand)]
    public async Task BothBotsTakeUsefulCastsOrLandsAndDrawWhenTheCastOnlyHurtsThem(int seats, bool shipped, string name, ZoneType to)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: [name, "Island"]));
        var you = game.Alice;
        var top = you.Zones.Library.CardsView[0];
        game.Place(you, "Forest");
        game.Place(you, "Island");
        game.Place(you, "Swamp");
        game.SetAgent(you, shipped ? BotSeat.Create(you, BotSeat.ConfigFor("Library fixture", 1)) : new HeuristicBotAgent());

        game.Enter(you, Spock);
        await game.ResolveAsync();

        Assert.Equal(to, top.Zone);
        if (name == "Forest") Assert.True(Assert.IsAssignableFrom<Permanent>(top).IsTapped);
    }
}
