using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>The bots' rule for a scry, surveil or mill ability (<see cref="LibraryActivationPolicy"/>): no mill,
/// no look into an empty library, and no permanent given up that is worth more than the look (CR 701.21a).</summary>
public sealed class LibraryActivationPolicyTests
{
    public static TheoryData<string> Agents => new() { "client bot", "engine bot" };

    private static IPlayerAgent AgentFor(string which, Player self) => which == "client bot"
        ? new BotPlayerAgent(self, new BotConfig(ArchetypeName: "Midrange", Strategy: "heuristic"))
        : new HeuristicBotAgent();

    private static Permanent Put(TestGame game, string name)
    {
        var permanent = (Permanent)game.Place(game.Alice, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static bool Offered(TestGame game, Permanent source) =>
        LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.ActivateAbility>().Any(a => ReferenceEquals(a.Ability.Source, source));

    [Theory]
    [MemberData(nameof(Agents))]
    public async Task VisceraSeer_GivesUpNoRealCreature_ForScryOne(string which)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]));
        var seer = Put(game, "Viscera Seer");
        Put(game, "Grizzly Bears");

        var action = await AgentFor(which, game.Alice).ChoosePriorityActionAsync(game.Context(game.Alice));

        action.Should().NotBeOfType<PriorityAction.ActivateAbility>();
        Offered(game, seer).Should().BeFalse("the Seer and the Bears are each worth more than one card looked at");
    }

    [Fact]
    public void VisceraSeer_MayGiveUpACreatureThatComesBack()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]));
        var seer = Put(game, "Viscera Seer");
        Put(game, "Young Wolf");

        Offered(game, seer).Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Agents))]
    public async Task NeitherBot_Mills(string which)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]), new TestSeat(Deck: ["Island", "Island"]));
        var bell = Put(game, "Ghoulcaller's Bell");

        var action = await AgentFor(which, game.Alice).ChoosePriorityActionAsync(game.Context(game.Alice));

        action.Should().NotBeOfType<PriorityAction.ActivateAbility>();
        Offered(game, bell).Should().BeFalse();
    }

    [Fact]
    public void AScry_IsOffered_OnlyWithACardToLookAt()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]));
        var seer = Put(game, "Sigiled Starfish");

        Offered(game, seer).Should().BeTrue();
        foreach (var card in game.Alice.Zones.Library.GetCards().ToList()) game.Alice.Zones.Library.RemoveCard(card);
        Offered(game, seer).Should().BeFalse();
    }
}
