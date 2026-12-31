using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("The declaration and the resolution can see different boards in two- and four-seat games.")]
public sealed partial class WatchedEventConditionsInAGameTests
{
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
}
