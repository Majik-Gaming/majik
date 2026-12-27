using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class InterruptedManaPaymentInAGameTests
{
    [Theory]
    [InlineData("activate", "pay")]
    [InlineData("activate", "cancel")]
    [InlineData("activate", "impossible")]
    [InlineData("suspend", "pay")]
    [InlineData("suspend", "cancel")]
    [InlineData("suspend", "impossible")]
    [InlineData("resolve", "pay")]
    [InlineData("resolve", "cancel")]
    [InlineData("resolve", "decline")]
    [InlineData("resolve", "impossible")]
    [ExpectsContainedFault]
    public async Task AStoppedSearchLetsTheRemoteSeatPayOrBackOut(string action, string answer)
    {
        using var cap = ManaPaymentResolver.WithStateCap(0);
        var suspend = action == "suspend";
        var activation = action == "activate";
        var outlet = suspend ? "Phyrexian Altar" : "Phyrexian Tower";
        var possible = answer != "impossible";
        var hostName = action == "resolve" ? "Ornithopter" : "Wastes";
        var table = LiveTable.Create(
            new Seat(Hand: suspend ? ["Rift Bolt"] : [],
                Battlefield: possible ? [hostName, outlet, "Grizzly Bears"] : [hostName]), new Seat());
        using var facade = table.Facade;
        var host = (Permanent)table.In(table.Alice, ZoneType.Battlefield, hostName);
        var bolt = suspend ? (Card)table.In(table.Alice, ZoneType.Hand, "Rift Bolt") : null;
        var source = possible ? table.In(table.Alice, ZoneType.Battlefield, outlet) : null;
        var victim = possible ? table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears") : null;
        var resolved = 0;
        var ability = new ActivatedAbility(host, table.Alice,
            costs: activation ? [new ManaCostCost(ManaCost.Parse("{2}")), AdditionalCost.Tap(host)] : [],
            effects: [new ProbeEffect(table.Alice, !activation, () => resolved++)]);
        if (!suspend) host.AddAbility(ability);
        var asked = 0;
        var sent = false;
        bool? offered = null;
        table.YesNoAnswer = answer != "decline";
        if (victim is not null) table.PreferTargets.Add(victim.InstanceId);
        table.ManaAnswer = p =>
        {
            asked++;
            p.ManaPayment!.AutoPayAvailable.Should().BeFalse();
            if (activation) p.ManaPayment.Abilities!.Should().NotContain(a => a.PermanentId == host.InstanceId);
            return answer == "cancel" ? new CancelCastCommand() : NameOutput(p, twice: true);
        };
        table.ManaAnswerAfterRefusal = p => NameOutput(p, twice: false);
        await table.RunAsync(p =>
        {
            if (sent || !table.AliceTurn || !table.IsMain) return null;
            sent = true;
            if (suspend)
            {
                var option = p.LegalActions?.CastOptions?.SingleOrDefault(o =>
                    o.CardInstanceId == bolt!.InstanceId && o.Kind == "Suspend");
                offered = option is not null;
                return option is null ? null : new CastSpellCommand(bolt!.InstanceId, [], null, null, option.Id);
            }

            offered = p.LegalActions?.ActivatableAbilities.Any(a =>
                a.PermanentInstanceId == host.InstanceId && a.AbilityId == ability.Id) == true;
            return offered == true ? new ActivateAbilityCommand(host.InstanceId, ability.Id) : null;
        });

        offered.Should().Be(possible || action == "resolve");
        asked.Should().Be(possible && answer != "decline" ? 1 : 0);
        var paid = answer == "pay";
        if (paid) table.Problems.Should().ContainSingle(problem => problem.StartsWith("ChooseManaCommand rejected"));
        else table.Problems.Should().BeEmpty();
        if (action == "resolve")
            table.Prompts.Count(p => p.YesNoView?.Question.Contains("gain a benefit") == true).Should().Be(possible ? 1 : 0);
        if (victim is not null)
            victim.Zone.Should().Be(paid ? ZoneType.Graveyard : ZoneType.Battlefield);
        if (bolt is not null)
        {
            bolt.Zone.Should().Be(paid ? ZoneType.Exile : ZoneType.Hand);
            bolt.SuspendTimeCounters.Should().Be(paid ? 1 : null);
        }
        else resolved.Should().Be(paid ? 1 : 0);
        host.IsTapped.Should().Be(activation && paid);
        table.Alice.ManaPool.Total.Should().Be(0);

        ChooseManaCommand NameOutput(PromptDto prompt, bool twice)
        {
            var output = prompt.ManaPayment!.Abilities!.Single(a =>
                a.PermanentId == source!.InstanceId && a.Produces == (suspend ? "{R}" : "{B}{B}"));
            var use = new ManaAbilityUseDto(output.PermanentId, output.Ability);
            return new ChooseManaCommand([], Plan: new PaymentPlanDto(twice ? [use, use] : [use]));
        }
    }

    private sealed class ProbeEffect(Player payer, bool optional, Action paid) : IEffect
    {
        public string Description => "payment probe";

        public async ValueTask ExecuteAsync(ResolutionContext context)
        {
            if (!optional || await ResolutionPayment.TryPayAsync(
                    PaymentOffer.MayPay(payer, ManaCost.Parse("{2}"), null, "gain a benefit", BotIntent.None),
                    context with { Source = null, SourceCard = null }))
                paid();
        }
    }
}
