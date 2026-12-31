using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("The declaration and the resolution can see different boards in two- and four-seat games.")]
[Trait("NotAGuard", "Plays and admits one named card release cohort.")]
public sealed partial class WatchedEventConditionsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheReleasedCardsPassStrictDeckAdmission(int seats)
    {
        const string release = "Majik.Core.Api.Tests/Definitions/released-cards/watched-event-conditions.tsv";
        var cards = Ratchet.Rows(Ratchet.Working.Read(release)).Select(row => row[0]).ToArray();
        Assert.Equal(24, cards.Length);
        Assert.Empty(CardPlayability.RefusedIn(cards, EmbeddedCardRepository.Shared, seats));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Hologram Janeway")]
    [InlineData("La'An Noonien-Singh, Security")]
    [InlineData("Tactical Officer")]
    [InlineData("Una Chin-Riley, Number One")]
    [InlineData("The Chief Warg")]
    [Validates("Hologram Janeway", 1)]
    [Validates("La'An Noonien-Singh, Security", 1)]
    [Validates("Tactical Officer", 1)]
    [Validates("Una Chin-Riley, Number One", 1)]
    [Validates("The Chief Warg", 2)]
    public async Task APrintedAttackRewardUsesTheBoardAtDeclaration(string card)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var qualifies in new[] { false, true })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Players[^1];
            var source = (Permanent)game.Place(you, card);
            var blocker = Bear(game, opponent);
            var reservePower = card == "The Chief Warg" ? 4 : 8 - source.GetEffectivePower();
            var reserve = new WatchedCreatureFixtures.Creature(Power: qualifies ? reservePower : reservePower - 1).Place(game, you);
            if (card is "Hologram Janeway" or "Una Chin-Riley, Number One") game.Script(you).QueueTargets([source]);
            if (card == "La'An Noonien-Singh, Security") game.Script(you).QueueTargets([blocker]);
            var hand = you.Zones.Hand.Count;
            var life = you.LifeTotal;
            var power = source.GetEffectivePower();

            await Declare(game, you, (source, opponent));
            Assert.Equal(qualifies, HasFired(game, source));
            game.Leave(reserve, ZoneType.Exile);
            await game.ResolveAsync();

            var reward = qualifies ? 1 : 0;
            switch (card)
            {
                case "Hologram Janeway":
                    Assert.Equal(reward, source.Counters.Count(CounterType.PlusOnePlusOne));
                    break;
                case "La'An Noonien-Singh, Security":
                    Assert.Equal(!qualifies, BlockLegality.CanBlock(blocker, source, out _));
                    break;
                case "Tactical Officer":
                    Assert.Equal(reward, source.Counters.Count(CounterType.PlusOnePlusOne));
                    Assert.Equal(!qualifies, source.IsTapped);
                    break;
                case "Una Chin-Riley, Number One":
                    Assert.Equal(power + 2 * reward, source.GetEffectivePower());
                    Assert.Equal(qualifies, source.HasEffectiveKeyword("First strike"));
                    break;
                case "The Chief Warg":
                    Assert.Equal(hand + reward, you.Zones.Hand.Count);
                    Assert.Equal(life - reward, you.LifeTotal);
                    break;
            }
        }
    }

    // Lost Caverns of Ixalan release notes: check the Dinosaur after the declaration (CR 508.3a, 509.3a).
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Burning Sun Cavalry")]
    [InlineData("Wildwood Tracker")]
    [Validates("Burning Sun Cavalry", 1)]
    [Validates("Wildwood Tracker", 1)]
    public async Task WhileAndInterveningIfHaveDifferentResultsAfterLossOfTheCreature(string card)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var removed in new[] { false, true })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var source = (Permanent)game.Place(you, card);
            var support = new WatchedCreatureFixtures.Creature(Type: CardSubtype.Dinosaur).Place(game, you);
            var power = source.GetEffectivePower();
            var toughness = source.GetEffectiveToughness();
            await Declare(game, you, (source, game.Players[^1]));
            Assert.True(HasFired(game, source));
            if (removed) game.Leave(support, ZoneType.Exile);
            await game.ResolveAsync();
            var bonus = !removed || card == "Burning Sun Cavalry" ? 1 : 0;
            Assert.Equal(power + bonus, source.GetEffectivePower());
            Assert.Equal(toughness + bonus, source.GetEffectiveToughness());
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Takenuma Bleeder", 1)]
    public async Task ATrailingIfAsksOnlyOnResolution(int seats)
    {
        foreach (var keepsDemon in new[] { false, true })
        {
            using var game = Seats(seats);
            var source = (Permanent)game.Place(game.Alice, "Takenuma Bleeder");
            var demon = new WatchedCreatureFixtures.Creature(Type: CardSubtype.Demon).Place(game, game.Alice);
            var life = game.Alice.LifeTotal;
            await Declare(game, game.Alice, (source, game.Players[^1]));
            Assert.True(HasFired(game, source));
            if (!keepsDemon) game.Leave(demon, ZoneType.Exile);
            await game.ResolveAsync();
            Assert.Equal(life - (keepsDemon ? 0 : 1), game.Alice.LifeTotal);
        }
    }

    private static bool HasFired(TestGame game, Permanent source) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Any(ability => ability.Source == source);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Atlas, Sizable Stooge", 2)]
    public async Task AtlasCountsPowerWhenItsAbilityResolves(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var atlas = (Permanent)game.Place(you, "Atlas, Sizable Stooge");
        var leaving = new WatchedCreatureFixtures.Creature(Power: 4).Place(game, you);
        new WatchedCreatureFixtures.Creature(Power: 4).Place(game, game.Players[^1]);
        var before = you.LifeTotal;
        var atlasCounts = atlas.GetEffectivePower() >= 4 ? 1 : 0;
        await Declare(game, you, (atlas, game.Players[^1]));
        game.Leave(leaving, ZoneType.Exile);
        new WatchedCreatureFixtures.Creature(Power: 5).Place(game, you);
        new WatchedCreatureFixtures.Creature(Power: 4).Place(game, you);
        new WatchedCreatureFixtures.Creature(Power: 3).Place(game, you);
        await game.ResolveAsync();
        Assert.Equal(before + 2 + atlasCounts, you.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Jedit Ojanen of Efrava", 2)]
    public async Task JeditGivesItsCatWarriorForestwalk(int seats)
    {
        using var game = Seats(seats);
        var actor = game.Alice;
        var opponent = game.Players[^1];
        var jedit = (Permanent)game.Place(actor, "Jedit Ojanen of Efrava");
        var blocker = Bear(game, opponent);
        game.Place(opponent, "Forest");
        await Declare(game, actor, (jedit, opponent));
        await game.ResolveAsync();
        var cat = Assert.Single(actor.Zones.Battlefield.CardsView.OfType<Permanent>(), p => p.IsToken);
        Assert.Contains(CardSubtype.Cat, cat.GetEffectiveSubtypes());
        Assert.Contains(CardSubtype.Warrior, cat.GetEffectiveSubtypes());
        Assert.Equal(2, cat.GetEffectivePower());
        Assert.Equal(2, cat.GetEffectiveToughness());
        Assert.False(BlockLegality.CanBlock(blocker, cat, out _));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Primal Cocoon", 1)]
    [Validates("Primal Cocoon", 2)]
    [Validates("Primal Cocoon", 3)]
    public async Task CocoonGrowsItsOwnHostAndLeavesWhenThatHostAttacks(int seats)
    {
        using var game = Seats(seats);
        var host = Bear(game, game.Alice);
        var other = Bear(game, game.Alice);
        var opponent = game.Players[^1];
        var aura = await CastAura(game, "Primal Cocoon", host, "{G}");
        game.SetTurn(opponent);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(0, host.Counters.Count(CounterType.PlusOnePlusOne));
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(1, host.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, other.Counters.Count(CounterType.PlusOnePlusOne));
        await Declare(game, game.Alice, (other, opponent));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, aura.Zone);
        await Declare(game, game.Alice, (host, opponent));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Equal(1, host.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Worf, Honor-Bound Warrior", 1)]
    [Validates("Worf, Honor-Bound Warrior", 2)]
    public async Task WorfDoublesHisPowerButKeepsHisToughness(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var worf = (Permanent)game.Place(you, "Worf, Honor-Bound Warrior");
        var reserve = new WatchedCreatureFixtures.Creature(Power: 6).Place(game, you);
        var rock = (Permanent)game.Place(you, "Sol Ring");
        game.SetTurn(you);
        game.Script(you).QueueChoice(_ => [reserve, rock]);
        Assert.True(await game.ActivateAsync(you, worf.EffectiveAbilities.OfType<IActivatedAbility>().Single()));
        await game.ResolveAsync();
        Assert.True(reserve.IsTapped);
        Assert.True(rock.IsTapped);
        Assert.False(worf.IsTapped);
        Assert.Equal(1, worf.Counters.Count(CounterType.PlusOnePlusOne));
        await Declare(game, you, (worf, game.Players[^1]));
        game.Leave(reserve, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(4, worf.GetEffectivePower());
        Assert.Equal(2, worf.GetEffectiveToughness());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Mockingbird, Bobbi Morse", 1)]
    public async Task HerCounterGoesOnTheCreatureThatWasDealtDamage(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var bird = (Permanent)game.Place(you, "Mockingbird, Bobbi Morse");
        var shock = game.Place(opponent, "Shock", ZoneType.Hand);
        game.SetTurn(opponent);
        game.AddMana(opponent, "{R}");
        Assert.True(await game.CastAsync(opponent, shock, bird));
        await game.ResolveAsync();
        Assert.Equal(2, bird.MarkedDamage);
        Assert.Equal(1, bird.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Vraska's Conquistador", 1)]
    public async Task ConquistadorChecksForVraskaAgainAfterTargetsAreChosen(int seats)
    {
        foreach (var remove in new[] { false, true })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var recipient = game.Players[^1];
            var source = (Permanent)game.Place(you, "Vraska's Conquistador");
            var walker = game.Place(you, (Permanent)DefinitionBuild.Build(
                CardDefinition.Planeswalker("Fixture Vraska", "", 5).WithSubtype(CardSubtype.Vraska).Build(), you));
            var youBefore = you.LifeTotal;
            var theirBefore = recipient.LifeTotal;
            game.Script(you).QueueTargets([recipient]);
            await Declare(game, you, (source, game.Bob));
            Assert.True(HasFired(game, source));
            if (remove) game.Leave(walker, ZoneType.Exile);
            await game.ResolveAsync();
            Assert.Equal(youBefore + (remove ? 0 : 2), you.LifeTotal);
            Assert.Equal(theirBefore - (remove ? 0 : 2), recipient.LifeTotal);
        }
    }
}
