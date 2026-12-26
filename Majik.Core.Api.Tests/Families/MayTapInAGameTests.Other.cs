using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Exercises the payment boundary with an untapped attacker and one fewer other creature than the price needs.")]
public sealed partial class MayTapInAGameTests
{
    public static TheoryData<string, string, int, bool, int> AttackingTapCases()
    {
        var cases = new TheoryData<string, string, int, bool, int>();
        const string release = "Majik.Core.Api.Tests/Definitions/released-cards/may-tap-fixed.txt";
        foreach (var row in Ratchet.Rows(Ratchet.Working.Read(release)))
        {
            var name = row[0];
            var printed = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText ?? "";
            var attack = Regex.Match(printed,
                @"attacks, you may (?<cost>tap (?<amount>an|another|two other) untapped [^.]+ you control)\. If you do,");
            if (!attack.Success) continue;

            var amount = attack.Groups["amount"].Value;
            foreach (var seats in new[] { 2, 4 })
                cases.Add(name, attack.Groups["cost"].Value, amount == "two other" ? 2 : 1, amount == "an", seats);
        }
        return cases;
    }

    // CR 118.3, 702.20b: the untapped attacker makes up the last permanent only if the noun includes it.
    [Theory]
    [MemberData(nameof(AttackingTapCases))]
    public async Task OnlyAnIncludedVigilantAttackerCanMakeUpTheLastPermanent(
        string name, string printedCost, int count, bool canTapSource, int seats)
    {
        using var game = New(seats);
        var family = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName);
        var line = Assert.Single(family.LinesOf(name), line => line.Reading.Parameters.Contains(printedCost, StringComparison.Ordinal));
        Assert.Contains(printedCost, family.TryRender(line.Reading));

        var source = (Permanent)game.Place(game.Alice, name);
        var others = Enumerable.Range(1, count - 1)
            .Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        game.SetTurn(game.Alice);
        using (game.Game.EnterScope()) EffectDef.GrantKeywords.GrantTo(source, "Vigilance");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Alice).QueueYesNo(canTapSource);
        var log = Watch(game);
        var observed = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, context =>
        {
            Assert.Contains(context.Stack.GetAll().OfType<TriggeredAbility>(), trigger => ReferenceEquals(trigger.Source, source));
            Assert.False(source.IsTapped);
            Assert.All(others, p => Assert.False(p.IsTapped));
            observed = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(observed);
        var offers = log.Entries.Select(e => e.Decision).OfType<YesNo>().Where(q => q.Offer is not null);
        if (canTapSource) Assert.Contains(printedCost, Assert.Single(offers).Offer!.Question);
        else Assert.Empty(offers);
        Assert.Equal(canTapSource, source.IsTapped);
        Assert.All(others, p => Assert.Equal(canTapSource, p.IsTapped));
    }
}
