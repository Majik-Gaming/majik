using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Players;
using Majik.Core.Rules;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Rules;

/// <summary>
/// #3925 — CR 119.4: a player can pay N life exactly when their life total is
/// N or more. Every life-payment gate asks <see cref="LifePayment.CanPay"/>.
/// The guard fails when engine code compares a life total itself, unless the
/// file is listed here as a comparison that is not a payment.
/// </summary>
[Trait("Category", "Guard")]
public sealed class LifePaymentGateGuardTests
{
    [Theory]
    [InlineData(20, 2, true)]
    [InlineData(2, 2, true)]   // equal to the life total: allowed (CR 119.4)
    [InlineData(1, 1, true)]
    [InlineData(1, 2, false)]
    [InlineData(0, 1, false)]
    [InlineData(0, 0, true)]   // paying 0 life is always possible
    [InlineData(-3, 0, true)]
    public void CanPay_IsLifeAtLeastTheAmount(int life, int amount, bool canPay)
    {
        var p = new TestGame(alice: new(Life: life)).Alice;
        LifePayment.CanPay(p, amount).Should().Be(canPay);
    }

    [Theory]
    [InlineData(2, 2, true)]
    [InlineData(3, 2, false)]
    [InlineData(1, 0, false)]
    public void IsLethal_WhenThePaymentLeavesZeroOrLess(int life, int amount, bool lethal)
    {
        var p = new TestGame(alice: new(Life: life)).Alice;
        LifePayment.IsLethal(p, amount).Should().Be(lethal);
    }

    /// <summary>Files that compare a life total for something other than
    /// paying life: thresholds, "more life than", P/T from life, the loss
    /// check and the bot's evaluation. Shrink-only.</summary>
    private static readonly HashSet<string> NotAPayment = new(StringComparer.Ordinal)
    {
        "CardData/Factories/BloodghastFactory.cs",                 // an opponent has 10 or less life
        "CardData/Factories/PreacherOfTheSchismFactory.cs",        // most life
        "CardData/Factories/TimelyReinforcementsFactory.cs",       // less life than an opponent
        "Costs/ManaPaymentCostedSources.cs",                       // #4023: auto-pay declines the last life; payable is CanActivate's
        "Players/Agents/AttackReselectionPolicy.cs",               // lethal combat damage, not a payment
        "Players/Agents/BotPolicies/AimForecast.cs",               // bot evaluation: expected damage against a life total
        "Players/Agents/BotPolicies/DelayedCombatActivation.cs",   // expected attack damage against the defender's life
        "Players/Agents/BotPolicies/DungeonChoices.cs",           // rank a room's life gain or damage
        "Players/Agents/BotPolicies/EngineXChoice.cs",                 // exact lethal X against an opponent
        "Players/Agents/BotPolicies/HoldPaidPrice.cs",             // bot evaluation: whether an attack wins
        "Players/Agents/BotPolicies/KeptCardsX.cs",                // the bot keeps half its life when it chooses X
        "Players/Agents/DividedDamagePolicy.cs",                  // the bot ranks opponents by life and checks for lethal damage
        "Players/Agents/GraveyardExileTargetPolicy.cs",           // the exile's life loss would take an opponent's last life
        "Players/Agents/ModeJudge.cs",                             // a mode whose life loss would lose the game, not a payment
        "Players/Agents/DamageEventCombatRisk.cs",                 // a damage forecast against a life total
        "Players/Agents/TollJudge.cs",                             // a damage forecast against a life total
        "Definitions/Costs/Discard.cs",                            // the bot's life floor, not a payment
        "Definitions/PrintedFlipFaces.cs",                         // state trigger life threshold
        "Effects/EntersUntappedCondition.cs",                      // #6489: life threshold
        "Effects/LifeGainReplacement.cs",                          // life threshold for replacing a gain
        "Players/Agents/HeuristicBotAgent.cs",                     // bot evaluation
        "Players/Agents/LifeLossRule.cs",                          // bot evaluation: what a cast or activation takes
        "Players/Agents/OpponentThreat.cs",                        // bot evaluation: lethal damage
        "Players/Agents/StateChangeTargets.cs",                    // bot evaluation: what an Aura takes when its host is tapped
        "Players/Agents/SacrificeGain.cs",                         // bot evaluation: what a sacrifice kills
        "Players/Agents/SkipTurnWorth.cs",                         // bot evaluation: lethal combat damage
        "Players/Player.cs",                                       // life bookkeeping
        "Primitives/Fx.cs",                                        // lives exchanged by the two players
        "Rules/LifePayment.cs",                                    // the rule itself
        "Rules/Sba/Checks/PlayerLifeCheck.cs",                     // CR 704.5a
        "ValueObjects/LifeTotal.cs",                               // the value type
        "Players/Agents/BlockChangeValue.cs",                       // combat and triggers would reduce the defender to zero
        "Players/Agents/TargetedDamageActivationPolicy.cs",       // the damage would take an opponent's last life
    };

    private static readonly Regex Comparison = new(
        @"LifeTotal\s*(<=|>=|<|>)(?!>)|(?<![=<])(<=|>=|<|>)\s*[\w.?()]*LifeTotal\b",
        RegexOptions.Compiled);

    [Theory]
    [InlineData("players.Max(player => player.LifeTotal)", false)]
    [InlineData("amount > player.LifeTotal", true)]
    [InlineData("amount <= player.LifeTotal", true)]
    [InlineData("player.LifeTotal < amount", true)]
    public void TheGuardMatchesLifeComparisonsAndSkipsLambdaArrows(string line, bool comparison) =>
        Comparison.IsMatch(line).Should().Be(comparison);

    [Fact]
    public void EveryLifeComparison_IsTheSharedRule_OrListedAsNotAPayment()
    {
        var root = CoreProjectRoot();
        var offenders = new List<string>();
        var listedSeen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.StartsWith("obj/", StringComparison.Ordinal) || rel.StartsWith("bin/", StringComparison.Ordinal)) continue;
            var code = File.ReadAllLines(file).Select(l =>
            {
                var i = l.IndexOf("//", StringComparison.Ordinal);
                return i >= 0 ? l[..i] : l;
            });
            if (!code.Any(l => Comparison.IsMatch(l))) continue;
            if (NotAPayment.Contains(rel)) listedSeen.Add(rel);
            else offenders.Add(rel);
        }
        offenders.Should().BeEmpty(
            "a life-payment gate asks LifePayment.CanPay (CR 119.4: life equal to the amount is enough); " +
            "a comparison that is not a payment is listed in NotAPayment");
        NotAPayment.Except(listedSeen).Should().BeEmpty("the list is shrink-only: remove an entry that no longer compares a life total");
    }

    private static string CoreProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.Core.Tests.csproj")))
            dir = dir.Parent;
        var testRoot = dir?.FullName
            ?? throw new InvalidOperationException("Could not locate Majik.Core.Tests project root.");
        return Path.Combine(Directory.GetParent(testRoot)!.FullName, "Majik.Core");
    }
}
