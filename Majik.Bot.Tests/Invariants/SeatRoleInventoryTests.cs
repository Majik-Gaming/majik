using FluentAssertions;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Invariants;

/// <summary>
/// The optional roles a seat of the engine or the bot takes besides <see cref="IPlayerAgent"/>. A
/// wrapper must keep every one of its inner agent's (<see cref="SeatProxies"/>), so a new role is
/// given to <see cref="SeatProxies"/> and named here, or it is a person's screen that no test wraps.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SeatRoleInventoryTests
{
    // Forwarded by SeatProxies: what a bot, a recording and a replay implement.
    private static readonly string[] Forwarded = ["IEntryDecisionAgent"];

    // A person's seat only (RemoteAgent). No test wraps one; SeatProxies throws if one does.
    private static readonly string[] PersonsScreen =
    [
        "ICorrectionDecider", "IEntryPromptScreen", "ILibraryPickScreen", "INumberPromptScreen",
        "IPendingDecision", "IRememberableQuestionScreen",
    ];

    [Fact]
    public void EveryOptionalRoleOfASeat_IsOneAWrapperKeepsOrAPersonsScreen()
    {
        var agents = new[] { typeof(IPlayerAgent).Assembly, typeof(Core.Api.RemoteAgent).Assembly, typeof(BotPlayerAgent).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsAssignableTo(typeof(IPlayerAgent)))
            .ToList();
        agents.Should().Contain([typeof(BotPlayerAgent), typeof(Core.Api.RemoteAgent)]);

        foreach (var agent in agents)
        {
            var roles = SeatProxies.OptionalRoles(agent).Select(role => role.Name).ToList();
            var known = agent == typeof(Core.Api.RemoteAgent) ? Forwarded.Concat(PersonsScreen) : Forwarded;
            roles.Should().BeSubsetOf(known, $"{agent.Name}: a role no wrapper keeps is dropped by every one");
        }
    }

    [Fact]
    public void AWrapperThatDropsARole_IsRefused()
    {
        using var game = new TestGame();
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default"));

        var act = () => SeatProxies.RequireEveryRole(bot, new ScriptedAgent());

        act.Should().Throw<NotSupportedException>().WithMessage("*drops IEntryDecisionAgent*");
    }
}
