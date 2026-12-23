using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.KeywordLines;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>Named games, kept because the kit plays each family's lines apart: here one line of the card makes what
/// another line of it reads (a token, a counter), and the two are seen on the same object (CR 611.3a, 613.4).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class LinesTogetherInAGameTests
{
    private static TestGame NewGame() =>
        new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library), playersGame: true);

    private static async Task<Permanent> Cast(TestGame game, string name, params object[] targets)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, KeywordLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        if (targets.Length > 0) game.Script(game.Alice).QueueTargets(targets);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue($"{name} is cast");
        await game.ResolveAsync();
        return (Permanent)card;
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task TheCounterDominionSupervisorPutsGivesTrampleOnlyToACreatureOfYours(bool opponents)
    {
        using var game = NewGame();
        var (attacks, defends) = opponents ? (game.Bob, game.Alice) : (game.Alice, game.Bob);
        var giant = (Permanent)game.Place(attacks, "Hill Giant");
        await Cast(game, "Dominion Supervisor", giant);
        giant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);

        var blocker = (Permanent)game.Place(defends, "Memnite");
        var fought = await Fight(game, attacks, [giant], (blocker, giant));

        fought.Blocked(blocker, giant).Should().BeTrue();
        fought.DealtBy(giant, defends).Should().Be(opponents ? 0 : 3);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task ATokenOkoyeMakesHasFirstStrikeAsItAttacksAndACardDoesNot(bool token)
    {
        using var game = NewGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await Cast(game, "Okoye, Dora Milaje Leader");
        var tokens = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken).ToList();
        tokens.Should().HaveCount(2).And.OnlyContain(t => !t.HasEffectiveKeyword("First strike"), "none attacks yet");

        var attacker = token ? tokens[0] : bears;
        attacker.ClearSummoningSickness();
        var blocker = (Permanent)game.Place(game.Bob, "Memnite");
        var fought = await Fight(game, game.Alice, [attacker], (blocker, attacker));

        fought.Blocked(blocker, attacker).Should().BeTrue();
        blocker.Zone.Should().Be(ZoneType.Graveyard);
        fought.DealtBy(blocker, attacker).Should().Be(token ? 0 : 1);
    }

    [Fact]
    public async Task TheCounterTrainingRegimenPutsGivesTrampleInThatCombat()
    {
        using var game = NewGame();
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        var plain = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await Cast(game, "Training Regimen");
        var blocker = (Permanent)game.Place(game.Bob, "Memnite");
        game.Script(game.Alice).QueueTargets([giant]);

        var fought = await Fight(game, game.Alice, [giant], (blocker, giant));

        giant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        fought.DealtBy(giant, game.Bob).Should().Be(3);
        plain.HasEffectiveKeyword("Trample").Should().BeFalse();

        // An opponent's combat puts no counter, and their creature with one has no trample.
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CountersService.Add(theirs, CounterType.PlusOnePlusOne, 1);
        await Fight(game, game.Bob, [theirs]);
        giant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        theirs.HasEffectiveKeyword("Trample").Should().BeFalse();
    }

    [Fact]
    public async Task GeistHonoredMonkCountsTheSpiritsItMakes()
    {
        using var game = NewGame();
        var monk = (Creature)await Cast(game, "Geist-Honored Monk");

        // CR 208.2a: itself and its two Spirits.
        (monk.GetEffectivePower(), monk.GetEffectiveToughness()).Should().Be((3, 3));
    }
}
