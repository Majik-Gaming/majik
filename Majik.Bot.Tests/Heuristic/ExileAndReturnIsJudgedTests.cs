using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>
/// The bot exiles and returns a creature of its own only when that gains something: it saves one, uses an entry again
/// or comes with a card or a counter (CR 400.7, 603.6a).
/// </summary>
public sealed class ExileAndReturnIsJudgedTests
{
    private static Creature Put(TestGame game, bool mine, string name)
    {
        var creature = (Creature)game.Place(mine ? game.Alice : game.Bob, name);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static Card Hand(TestGame game, string name)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "{3}{W}{U}{U}");
        return spell;
    }

    private static bool Offered(TestGame game, Card spell) =>
        LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.CastSpell>().Any(cast => ReferenceEquals(cast.Card, spell));

    [Theory]
    [InlineData("Momentary Blink", "Grizzly Bears", false)]
    [InlineData("Momentary Blink", "Elvish Visionary", true)]
    [InlineData("Displace", "Grizzly Bears", false)]
    [InlineData("Liberate", "Grizzly Bears", false)]
    [InlineData("Blur", "Grizzly Bears", true)]
    [InlineData("Daydream", "Grizzly Bears", true)]
    public void ItIsCastOnlyForAGain(string name, string creature, bool cast)
    {
        // Blur draws a card: a library that can spare it.
        using var game = new TestGame(alice: new(Deck: ["Island", "Island", "Island"]));
        Put(game, mine: true, creature);
        var spell = Hand(game, name);
        game.SetTurn(game.Alice);

        Offered(game, spell).Should().Be(cast);
    }

    // CR 608.2b: the returned creature is a new object, so the removal spell finds nothing.
    [Fact]
    public async Task ItSavesACreatureARemovalSpellTargets()
    {
        using var game = new TestGame();
        var bear = Put(game, mine: true, "Grizzly Bears");
        var blink = Hand(game, "Momentary Blink");
        var murder = game.Place(game.Bob, "Murder", ZoneType.Hand);
        game.AddMana(game.Bob, "{1}{B}{B}");
        (await game.CastAsync(game.Bob, murder, bear)).Should().BeTrue();

        Offered(game, blink).Should().BeTrue();
    }

    [Fact]
    public async Task ItAimsAtTheCreatureWhoseEntryItCanUseAgain()
    {
        using var game = new TestGame();
        var giant = Put(game, mine: true, "Hill Giant");
        var visionary = Put(game, mine: true, "Elvish Visionary");
        var (giantWas, visionaryWas) = (giant.Ref, visionary.Ref);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var spell = Hand(game, "Momentary Blink");
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice,
            new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1)));

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, []))).Should().BeTrue();
        await game.ResolveAsync();

        visionary.Ref.Should().NotBe(visionaryWas);
        giant.Ref.Should().Be(giantWas);
    }
}
