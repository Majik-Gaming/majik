using System.Reflection;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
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

    // What these methods still ask by name: not one of the questions that have a policy list.
    private static readonly HashSet<string> OtherQuestions =
    [
        "CastJudge.AsAnnounced", "CastJudge.PreparesOwnCast", "CastJudge.CastsAFace", "CastJudge.WorthKicking",
        "CreatureSacrificeActivationPolicy.NetCast", "CreatureSacrificeActivationPolicy.Wins",
        "DoubleCountersPolicy.PayableKicker", "SpellCopyPolicy.IsNextCastCopyActivation", "GroupTapPolicy.IsGroup",
        // Of the client's bot: a last life or a sacrifice paid by any action, a permanent's entry, X, a loyalty ability.
        "BotLifePolicy.Refuses", "LifeLossRule.Refuses", "CreatureSacrificeActivationPolicy.Refuses",
        "EntryReturnPolicy.WorthCasting", "EmptySpellRule.TargetPools", "XCastRule.WastesTheCard", "XCastRule.ChooseX", "XCastRule.ChooseXFor",
        "DrawRule.RefusesActivation", "HandRedrawPolicy.WorthActivating",
    ];

    [Theory]
    [InlineData("Majik.Core/Players/Agents/HeuristicBotAgent.cs", "ChooseTargetsAsync", "ChooseXAsync",
        "PickHighestPriorityCast", "AppendInHandBids", "PickActivatedAbility", "Holds")]
    [InlineData("Majik.Bot/BotPlayerAgent.cs", "ChooseTargetsAsync", "ChooseXAsync")]
    [InlineData("Majik.Bot/Heuristic/TargetPolicy.cs", "Pick")]
    [InlineData("Majik.Bot/Search/LegalActionEnumerator.cs", "ForPriority")]
    public void DecisionEntryPointsDoNotNameIndividualPolicies(string path, params string[] methods)
    {
        var source = File.ReadAllText(Path.Combine(Ratchet.RepoRoot(), path));
        var calls = new List<string>();
        foreach (var method in methods)
        {
            var declaration = Regex.Match(source, $@"(?m)^    (?:public|private|internal) [^\r\n]+ \b{method}\(");
            Assert.True(declaration.Success, $"Update the policy guard to find {method} in {path}.");
            var next = Regex.Match(source[(declaration.Index + declaration.Length)..],
                @"(?m)^    (?:public|private|internal) ");
            var end = next.Success ? declaration.Index + declaration.Length + next.Index : source.Length;
            calls.AddRange(NamedIn(source[declaration.Index..end]).Select(call => $"{method}: {call}"));
        }
        Assert.True(calls.Count == 0, $"{path} asks these rules by name. The bots find their rules by themselves: put each "
            + "in a class of its own file under Majik.Core/Players/Agents/BotPolicies (Majik.Bot/BotPolicies for the client's bot "
            + "alone) and remove the call. TokenCopyTargets.cs is an example, docs/reference/bot-policies.md says how."
            + Environment.NewLine + string.Join(Environment.NewLine, calls));
    }

    private static IEnumerable<string> NamedIn(string body)
    {
        var classes = PolicyTypes().Select(type => type.Name).ToHashSet();
        return Regex.Matches(body, @"\b(\w*(?:Policy|Judge|Rule))\.\w+").Select(match => match.Value)
            .Where(call => !OtherQuestions.Contains(call))
            .Concat(Regex.Matches(body, @"\b\w+\b").Select(match => match.Value).Where(classes.Contains));
    }

    [Theory]
    [InlineData(".Where(a => RevealDamageActivationPolicy.Worth(a, ctx) is not false)")]
    [InlineData("|| CastJudge.WaitsForPhasingEntry(ctx, card)")]
    [InlineData("if (DrawRule.PickPlayers(ctx, self, request) is { } drawers) return drawers;")]
    [InlineData("new TokenCopyTargets()")]
    public void ARuleAskedByNameIsFound(string line) => Assert.Single(NamedIn(line));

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
            .. CoreBotPolicies.CastSetupList.Engine, .. ClientBotPolicies.CastSetupList.Client,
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
    public void TwoPoliciesShareAPositionOnlyWhereTheOrderChangesNothing()
    {
        TargetChoice[] targets = [new ExampleTargets(), new ExampleTargets()];
        Assert.Throws<InvalidOperationException>(() => DecisionPolicy.InOrder(targets, rule => rule.EngineOrder));
        ActivationCheck[] checks = [new ExampleCheck(), new ExampleCheck()];
        Assert.Equal(checks, DecisionPolicy.InOrder(checks, rule => rule.EngineOrder));
    }

    private sealed class ExampleTargets() : TargetChoice(10)
    {
        internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
            ref object? aim, IEnumerable<object>? ranked) => null;
    }

    private sealed class ExampleCheck() : ActivationCheck(10)
    {
        internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) => true;
    }
}
