using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>The bots do not return their own permanents to hand for nothing (CR 400.3): neither with a spell that returns a
/// group nor with an activated ability, while the offer a person gets stays as the rules have it (CR 602.2).</summary>
public sealed class ReturnToHandIsJudgedTests
{
    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static List<PriorityAction.ActivateAbility> Proposed(TestGame game, Permanent source) =>
        LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice).OfType<PriorityAction.ActivateAbility>()
            .Where(action => action.Ability is ActivatedAbility ability && ReferenceEquals(ability.Source, source)).ToList();

    private static bool Worth(TestGame game, Permanent source) => ReturnToHandActivationPolicy.WorthActivating(
        source.Abilities.OfType<ActivatedAbility>().First(), game.Alice, game.Context(game.Alice));

    private static async Task Shock(TestGame game, Permanent target)
    {
        var shock = game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        game.Script(game.Bob).QueueTargets([target]);
        (await game.CastAsync(game.Bob, shock)).Should().BeTrue("Shock is cast");
    }

    [Theory]
    [InlineData("Evacuation")]
    [InlineData("Sunder")]
    [InlineData("Upheaval")]
    public void AGroupSpellOntoOnlyItsOwnPermanents_IsNotProposed(string name)
    {
        using var game = new TestGame();
        Put(game, game.Alice, "Grizzly Bears");
        for (var i = 0; i < 6; i++) Put(game, game.Alice, "Island");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice).OfType<PriorityAction.CastSpell>()
            .Should().NotContain(cast => ReferenceEquals(cast.Card, spell));
    }

    [Theory]
    [InlineData("Temporal Adept", "Island", 3)]
    [InlineData("Seal of Removal", "Island", 0)]
    public void AReturnWithOnlyItsOwnToTake_IsNotProposed_AndIsOnceTheOtherSideHasSomething(string name, string land, int lands)
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, name);
        Put(game, game.Alice, "Grizzly Bears");
        for (var i = 0; i < lands; i++) Put(game, game.Alice, land);

        Proposed(game, source).Should().BeEmpty();
        Worth(game, source).Should().BeFalse();

        Put(game, game.Bob, "Hill Giant");

        Proposed(game, source).Should().NotBeEmpty();
        Worth(game, source).Should().BeTrue();
    }

    [Fact]
    public async Task ASelfReturn_IsHeldUntilThePermanentIsAboutToBeLost()
    {
        using var game = new TestGame();
        var spirit = Put(game, game.Alice, "Blinking Spirit");

        Proposed(game, spirit).Should().BeEmpty();

        await Shock(game, spirit);

        Proposed(game, spirit).Should().NotBeEmpty("returning it saves it from the Shock (CR 400.7)");
    }

    [Fact]
    public async Task AReturnOfItsOwnThreatenedCreature_IsProposed()
    {
        using var game = new TestGame();
        var seal = Put(game, game.Alice, "Seal of Removal");
        var bears = Put(game, game.Alice, "Grizzly Bears");

        await Shock(game, bears);

        Worth(game, seal).Should().BeTrue();
    }

    /// <summary>A free ability is not activated again while its return waits on the stack, or the bot would never pass.</summary>
    [Theory]
    [InlineData("Blinking Spirit", 0)]
    [InlineData("Darting Merfolk", 6)]
    public async Task ASelfReturnThatWaits_IsNotActivatedAgain(string name, int islands)
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, name);
        for (var i = 0; i < islands; i++) Put(game, game.Alice, "Island");
        await Shock(game, source);
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();

        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();

        Proposed(game, source).Should().BeEmpty();
        Worth(game, source).Should().BeFalse();
    }

    [Fact]
    public async Task AReturnOfItsOwnThatWaits_IsNotDoubledByAnother()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var first = Put(game, game.Alice, "Seal of Removal");
        var second = Put(game, game.Alice, "Seal of Removal");
        await Shock(game, bears);

        (await game.ActivateAsync(game.Alice, first.Abilities.OfType<ActivatedAbility>().Single(), bears)).Should().BeTrue();

        Worth(game, second).Should().BeFalse("the first already saves it");
    }

    /// <summary>Whole turns at two and four seats with a permanent that returns itself for free or for little, and one that
    /// returns any other: every bot reaches the end (CR 117.4).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BotsWithRepeatableReturns_PlayTheirTurnsToTheEnd(int seats)
    {
        string[] deck = [.. Enumerable.Repeat("Shock", 20), .. Enumerable.Repeat("Mountain", 20)];
        var seat = new TestSeat(Deck: deck);
        using var game = new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
        for (var i = 0; i < seats; i++)
        {
            var player = game.Players[i];
            foreach (var name in new[] { "Blinking Spirit", "Darting Merfolk", "Temporal Adept", "Seal of Removal", "Shimmering Wings" })
                if (Put(game, player, name) is { } put && name == "Shimmering Wings")
                    put.AttachTo(player.Zones.Battlefield.GetCards().OfType<Creature>().First());
            for (var land = 0; land < 5; land++) Put(game, player, land < 4 ? "Island" : "Mountain");
            game.SetAgent(player, new BotPlayerAgent(player, new BotConfig("Burn", RandomSeed: i + 1)));
        }
        var activated = game.Record<Majik.Core.Domain.DomainEvents.AbilityActivatedEvent>();

        await game.PlayFromStartAsync(turns: 2 * seats).WaitAsync(HangGuard.Bound);

        activated.Count.Should().BeLessThan(40 * seats);
    }
}
