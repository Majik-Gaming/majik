using System.Reflection;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

[Trait("Category", "Guard")]
public sealed class BotPolicyDispatchGuardTests
{
    private static Type[] PolicyTypes() =>
        new[] { typeof(HeuristicBotAgent).Assembly, typeof(BotPlayerAgent).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => !type.IsAbstract && typeof(DecisionPolicy).IsAssignableFrom(type)).ToArray();

    [Theory]
    [InlineData("Majik.Core/Players/Agents/HeuristicBotAgent.cs", "ChooseTargetsAsync", "ChooseXAsync",
        "PickHighestPriorityCast", "AppendInHandBids", "PickActivatedAbility")]
    [InlineData("Majik.Bot/BotPlayerAgent.cs", "ChooseTargetsAsync", "ChooseXAsync")]
    [InlineData("Majik.Bot/Heuristic/TargetPolicy.cs", "Pick")]
    public void DecisionEntryPointsDoNotNameIndividualPolicies(string path, params string[] methods)
    {
        var source = File.ReadAllText(Path.Combine(Ratchet.RepoRoot(), path));
        var policyName = new Regex(@"\b(?:" + string.Join("|", PolicyTypes().Select(type => Regex.Escape(type.Name)))
            + @")\b");
        var calls = new List<string>();
        foreach (var method in methods)
        {
            var declaration = Regex.Match(source, $@"(?m)^    (?:public|private|internal) [^\r\n]+ \b{method}\(");
            Assert.True(declaration.Success, $"Update the policy guard to find {method} in {path}.");
            var next = Regex.Match(source[(declaration.Index + declaration.Length)..],
                @"(?m)^    (?:public|private|internal) ");
            var end = next.Success ? declaration.Index + declaration.Length + next.Index : source.Length;
            var body = source[declaration.Index..end];
            foreach (Match match in policyName.Matches(body))
                calls.Add($"{method}: {match.Value}");
            foreach (Match match in Regex.Matches(body, @"\b(\w+Policy)\.(?:Pick|Choose\w*|HoldsSpell|WorthActivating|WorthCasting|TryAim)\("))
                calls.Add($"{method}: {match.Value}");
        }
        Assert.True(calls.Count == 0, "Add one policy under Players/Agents/BotPolicies, for example TokenCopyTargets.cs."
            + Environment.NewLine + string.Join(Environment.NewLine, calls));
    }

    [Fact]
    public void EveryPolicyIsRegisteredOnceAndHoldsNoGameState()
    {
        DecisionPolicy[] registered =
        [
            .. CoreBotPolicies.TargetChoiceList.Engine, .. ClientBotPolicies.TargetChoiceList.Client,
            .. ClientBotPolicies.TargetChoiceList.Strategy, .. CoreBotPolicies.TargetChoiceList.Ranked,
            .. CoreBotPolicies.CastHoldList.Engine, .. ClientBotPolicies.CastHoldList.Client,
            .. CoreBotPolicies.CastHoldList.BeforeAttackers,
            .. CoreBotPolicies.ActivationCheckList.Engine, .. ClientBotPolicies.ActivationCheckList.Client,
            .. CoreBotPolicies.XChoiceList.Engine, .. ClientBotPolicies.XChoiceList.Client,
            .. CoreBotPolicies.FutureCastValueList.Engine, .. ClientBotPolicies.FutureCastValueList.Client,
        ];
        Assert.Equal(PolicyTypes().Select(type => type.FullName).Order(),
            registered.Select(rule => rule.GetType().FullName).Distinct().Order());
        foreach (var group in registered.GroupBy(rule => rule.GetType()))
        {
            Assert.Single(group.Distinct(ReferenceEqualityComparer.Instance));
            Assert.Empty(group.Key.GetFields(BindingFlags.Instance | BindingFlags.DeclaredOnly
                | BindingFlags.Public | BindingFlags.NonPublic));
        }
    }

    [Fact]
    public void OptionalGoadAndCommittedAimKeepTheirSeatSpecificPrecedence()
    {
        using var game = new TestGame();
        var creature = game.Place(game.Bob, "Grizzly Bears");
        var request = new TargetRequest("up to one target creature", 0, 1, [creature])
        {
            Effect = new EffectDef.Goad(new Affected.Target(0), DurationDef.UntilYourNextTurn),
        };
        var context = game.Context();
        object? aim = creature;
        // The engine's goad passes on the only opponent. An empty answer wins and leaves the aim available.
        Assert.Empty(TargetChoice.First(CoreBotPolicies.TargetChoiceList.Engine, context, game.Alice, request, ref aim)!);
        Assert.Same(creature, aim);
        // The client honors its committed aim before asking its strategy for a target.
        Assert.Same(creature, Assert.Single(TargetChoice.First(ClientBotPolicies.TargetChoiceList.Client,
            context, game.Alice, request, ref aim)!));
        Assert.Null(aim);
    }

    [Fact]
    public void TwoPoliciesCannotTakeOnePosition()
    {
        DecisionPolicy[] rules = [new ExamplePolicy(), new ExamplePolicy()];
        Assert.Throws<InvalidOperationException>(() => DecisionPolicy.InOrder(rules, rule => rule.EngineOrder));
    }

    private sealed class ExamplePolicy() : DecisionPolicy(10, 0, 0);
}
