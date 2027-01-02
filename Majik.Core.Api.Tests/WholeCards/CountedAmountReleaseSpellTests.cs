using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

[Trait("Category", "Guard")]
public sealed class CountedAmountReleaseSpellTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void EveryReleasedCardIsAdmittedToTheGame(int seats)
    {
        const string cohort = "Majik.Core.Api.Tests/Definitions/released-cards/counted-amounts.txt";
        using var game = NewGame(seats);
        using var scope = game.Game.EnterScope();
        var names = Ratchet.Rows(Ratchet.Working.Read(cohort)).Select(row => row[0]).ToList();
        Assert.Equal(29, names.Count);
        foreach (var name in names)
        {
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            Assert.True(CardImplementation.IsPlayable(card, out var refusal), $"{name} at {seats} seats: {refusal}");
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDrawSpellsCountTheGreatestEligibleManaValueAfterAResponse(int seats)
    {
        foreach (var (name, mana, high, low, expected) in new[]
        {
            ("Rush of Knowledge", "4U", "Hill Giant", "Grizzly Bears", 2),
            ("One with the Machine", "3U", "Darksteel Ingot", "Sol Ring", 1),
            ("Traverse Eternity", "2UU", "Kokusho, the Evening Star", "History of Benalia", 3),
        })
        {
            using var game = NewGame(seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            game.Place(foe, "Darksteel Colossus");
            game.Place(you, "Walking Ballista");
            game.Place(you, "Ornithopter");
            if (name != "Rush of Knowledge") game.Place(you, "Ancient Brontodon");
            var outlier = game.Place(you, high);
            game.Place(you, low);
            await ScenarioKit.Cast(game, you, name, mana);
            game.Leave((Permanent)outlier, ZoneType.Exile);
            var draws = game.Record<CardDrawnEvent>();

            await game.ResolveAsync();

            Assert.Equal(expected, draws.Count(draw => draw.Player == you));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PumpAndDamageCountANewPermanentAndZeroDoesNotDealDamage(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var bear = (Permanent)game.Place(foe, "Grizzly Bears");
        game.Place(you, "Forest");
        await ScenarioKit.Cast(game, you, "Accelerated Mutation", "3GG", bear);
        var giant = (Permanent)game.Place(you, "Hill Giant");
        await game.ResolveAsync();
        Assert.Equal((6, 6), (bear.GetEffectivePower(), bear.GetEffectiveToughness()));

        await ScenarioKit.Cast(game, you, "Torrent of Fire", "3RR", foe);
        var high = (Permanent)game.Place(you, "Ancient Brontodon");
        var hits = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();
        Assert.Equal(8, Assert.Single(hits).Amount);

        await ScenarioKit.Cast(game, you, "Torrent of Fire", "3RR", foe);
        game.Leave(giant, ZoneType.Exile);
        game.Leave(high, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Single(hits);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Congregate", 1)]
    [Validates("Pledge of Unity", 1)]
    [Validates("Tidy Conclusion", 1)]
    [Validates("Union of the Third Path", 1)]
    public async Task LifeSpellsCountAtResolutionAndAfterAnEarlierInstruction(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var mine = (Permanent)game.Place(you, "Grizzly Bears");
        var theirs = (Permanent)game.Place(foe, "Hill Giant");
        await ScenarioKit.Cast(game, you, "Congregate", "3W", foe);
        game.Place(game.Bob, "Ornithopter");
        await game.ResolveAsync();
        Assert.Equal(26, foe.LifeTotal);
        Assert.Equal(20, you.LifeTotal);

        await ScenarioKit.Cast(game, you, "Pledge of Unity", "1GW");
        var added = (Permanent)game.Place(you, "Ornithopter");
        await game.ResolveAsync();
        Assert.Equal(22, you.LifeTotal);
        Assert.Equal(1, mine.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, added.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, theirs.Counters.Count(CounterType.PlusOnePlusOne));

        game.Place(you, "Prophetic Prism");
        await ScenarioKit.Cast(game, you, "Tidy Conclusion", "3BB", added);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, added.Zone);
        Assert.Equal(23, you.LifeTotal);

        await ScenarioKit.Cast(game, you, "Soul's Grace", "1W", theirs);
        game.Services.Effects.Register(PtEffects.BecomesPt(theirs, 7, 3));
        await game.ResolveAsync();
        Assert.Equal(30, you.LifeTotal);

        var hand = you.Zones.Hand.Count;
        await ScenarioKit.Cast(game, you, "Union of the Third Path", "2W");
        game.Place(you, "Island", ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Equal(hand + 2, you.Zones.Hand.Count);
        Assert.Equal(30 + hand + 2, you.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDrawSpellsCanResolveForZeroAndIllegalTargetsGiveNoLife(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Place(you, "Eiganjo Castle");
        game.Place(you, "Ornithopter");
        await ScenarioKit.Cast(game, you, "Raise the Alarm", "1W");
        await game.ResolveAsync();
        game.Script(you).QueueX(3);
        var ballista = (Permanent)await ScenarioKit.Cast(game, you, "Walking Ballista", "6");
        await game.ResolveAsync();
        Assert.Equal(3, ballista.Counters.Count(CounterType.PlusOnePlusOne));
        // CR 202.3e: the announced X stops contributing to mana value off the stack.
        var draws = game.Record<CardDrawnEvent>();
        foreach (var (name, mana) in new[]
                 { ("Rush of Knowledge", "4U"), ("One with the Machine", "3U"), ("Traverse Eternity", "2UU") })
        {
            await ScenarioKit.Cast(game, you, name, mana);
            await game.ResolveAsync();
        }
        Assert.Empty(draws);

        var first = game.Place(foe, "Hill Giant");
        var second = game.Place(foe, "Grizzly Bears");
        game.Place(you, "Sol Ring");
        await ScenarioKit.Cast(game, you, "Tidy Conclusion", "3BB", first);
        await ScenarioKit.Cast(game, you, "Soul's Grace", "1W", second);
        game.Leave(first, ZoneType.Exile);
        game.Leave(second, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(20, you.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [Validates("Chastise", 1)]
    public async Task AttackerRemovalReadsTheLastBodyOfTheLegalAttacker(int seats, bool exile)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var attacker = (Permanent)game.Place(foe, "Giant Spider");
        var idle = game.Place(foe, "Giant Spider");
        var white = (Permanent)game.Place(foe, "Savannah Lions");
        attacker.ClearSummoningSickness();
        white.ClearSummoningSickness();
        var spell = game.Place(you, exile ? "Exile" : "Chastise", ZoneType.Hand);
        var offered = false;
        game.Script(you).OtherTargets = request =>
        {
            Assert.Contains(attacker, request.LegalCandidates);
            Assert.DoesNotContain(idle, request.LegalCandidates);
            Assert.Equal(!exile, request.LegalCandidates.Contains(white));
            offered = true;
            return [attacker];
        };
        game.Script(foe).QueueAttackers(new CombatPlan([new(attacker, you), new(white, you)]));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(you, exile ? "2W" : "3W");
            return new PriorityAction.CastSpell(spell, []);
        });

        await game.RunTurnAsync(foe);

        Assert.True(offered);
        Assert.Equal(exile ? ZoneType.Exile : ZoneType.Graveyard, attacker.Zone);
        Assert.Equal(20 - 2 + (exile ? 4 : 2), you.LifeTotal);
    }

    [Theory]
    [InlineData(2, "Chastise", "3W")]
    [InlineData(4, "Chastise", "3W")]
    [InlineData(2, "Exile", "2W")]
    [InlineData(4, "Exile", "2W")]
    public async Task AnAttackerThatLeavesBeforeResolutionGivesNoLife(int seats, string spell, string mana)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var attacker = (Permanent)game.Place(foe, "Giant Spider");
        game.SetTurn(foe, StepStateType.DeclareBlockers);
        LiveAttack.Declare(foe, you, attacker);

        await ScenarioKit.Cast(game, you, spell, mana, attacker);
        game.Leave(attacker, ZoneType.Hand);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, attacker.Zone);
        Assert.Equal(20, you.LifeTotal); // CR 608.2b: all targets are illegal.
    }

    internal static TestGame NewGame(int seats)
    {
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        return seats == 2 ? new(deck, deck, playersGame: true) : new(deck, deck, deck, dave: deck, playersGame: true);
    }
}
