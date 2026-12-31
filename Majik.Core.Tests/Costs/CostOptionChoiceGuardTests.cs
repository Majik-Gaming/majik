using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #4015 — the class of "or" costs (CR 601.2b: the player announces which
/// option is paid). Every cost type that pays one of several options
/// ("...OrDiscard...", "...OrPay...", "...OrReveal...", and the parsed
/// "A or B" <see cref="OneOfAdditionalCost"/>) lets the player choose the
/// option (<see cref="IChooseCostOption"/>); a chosen option is the one paid.
/// </summary>
[Trait("Category", "Guard")]
public sealed class CostOptionChoiceGuardTests
{
    private readonly TestGame _game = new();
    private static readonly Regex OptionName = new(@"Or(Pay|Discard|Reveal|Sacrifice|Exile)[A-Z]", RegexOptions.CultureInvariant);

    [Fact]
    public void EveryOrCost_LetsThePlayerChooseTheOption()
    {
        var types = typeof(IAdditionalCost).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && (typeof(ICost).IsAssignableFrom(t) || typeof(IAdditionalCost).IsAssignableFrom(t))
                        && (OptionName.IsMatch(t.Name) || t == typeof(OneOfAdditionalCost)))
            .ToList();

        types.Should().Contain(typeof(OneOfAdditionalCost));
        types.Where(t => !typeof(IChooseCostOption).IsAssignableFrom(t)).Select(t => t.Name)
            .Should().BeEmpty("an 'or' cost asks which option is paid (CR 601.2b)");
    }

    private Player Alice()
    {
        var alice = _game.Alice;
        _game.Place(alice, new Instant("Lightning Bolt", "{R}"), ZoneType.Hand);
        var bears = new Creature("Grizzly Bears", "{1}{G}", 2, 2) { Controller = alice };
        _game.Place(alice, bears);
        return alice;
    }

    /// <summary>With both options payable, the one chosen is the one paid:
    /// the mana when chosen joins the total; the creature stays.</summary>
    [Fact]
    public void SacrificeOrPayMana_ManaChosen_AddsTheMana_AndSacrificesNothing()
    {
        var alice = Alice();
        var cost = (OneOfAdditionalCost)AdditionalCostSentence.Parse("sacrifice a creature or pay {3}{B}", null)!.Single();
        cost.CostOptions.Select(o => o.IsMana).Should().Equal(false, true);
        cost.CanPayOption(alice, null, 0).Should().BeTrue();

        cost.ManaAddedToTotal(alice, null).Should().BeNull("unasked, a creature is sacrificed (the old order)");
        cost.ChooseOption(1);
        cost.ManaAddedToTotal(alice, null).Should().Be(ManaCost.Parse("{3}{B}"));
        cost.ChosenCost.Should().BeNull("no creature is asked for");
        cost.Pay(alice).Should().BeTrue();
        cost.PaidMana.Should().BeTrue();
        alice.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Grizzly Bears");
    }

    [Fact]
    public void DiscardOrPayLife_LifeChosen_KeepsTheHand()
    {
        var alice = Alice();
        var cost = (OneOfAdditionalCost)AdditionalCostSentence.Parse("discard a card or pay 3 life", null)!.Single();
        cost.ChooseOption(1);
        cost.ChosenCost.Should().BeOfType<PayLifeAdditionalCost>();
        cost.Pay(alice).Should().BeTrue();
        cost.Paid.Should().BeSameAs(cost.ChosenCost);
        alice.LifeTotal.Should().Be(17);
        alice.Zones.Hand.GetCards().Should().ContainSingle();
    }

    [Fact]
    public void OneOf_TheChosenOptionIsPaid_NotTheFirst()
    {
        var alice = Alice();
        var cost = (OneOfAdditionalCost)AdditionalCostSentence.Parse("discard a card or pay {2}", null)!.Single();
        cost.CostOptions.Select(o => o.Label).Should().Equal("discard a card", "pay {2}");
        cost.ManaAddedToTotal(alice, null).Should().BeNull("unasked, the discard is paid first");
        cost.ChooseOption(1);
        cost.ChosenCost.Should().BeNull();
        cost.ManaAddedToTotal(alice, null).Should().Be(ManaCost.Parse("{2}"));
        cost.Pay(alice).Should().BeTrue();
        cost.PaidMana.Should().BeTrue();
        alice.Zones.Hand.GetCards().Should().ContainSingle("nothing was discarded");
    }

    // CR 601.2h: a chosen way that can't be paid any more fails. The other way isn't paid in its place.
    [Fact]
    public void OneOf_AChosenOptionThatIsGone_IsNotReplacedByTheOther()
    {
        var alice = Alice();
        var cost = (OneOfAdditionalCost)AdditionalCostSentence.Parse("sacrifice a creature or discard a card", null)!.Single();
        cost.ChooseOption(0);
        alice.Zones.Battlefield.RemoveCard(alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Grizzly Bears"));
        cost.CanPay(alice).Should().BeFalse();
        cost.Pay(alice).Should().BeFalse();
        alice.Zones.Hand.GetCards().Should().ContainSingle("nothing was discarded");
    }

    [Fact]
    public void Bots_KeepTheOldOrder_TheFirstOptionThatIsNotMana()
    {
        var options = new object[] { new CostOption(0, "pay {2}", IsMana: true), new CostOption(1, "discard a card") };
        CostOptionPolicy.TryChoose(new ChoiceRequest(ChoiceKind.PickN, "how", 1, 1, options, Intent: BotIntent.CostOption), out var answer)
            .Should().BeTrue();
        answer.Should().Equal(options[1]);
        CostOptionPolicy.TryChoose(new ChoiceRequest(ChoiceKind.PickN, "x", 1, 1, options, Intent: BotIntent.Discard), out _)
            .Should().BeFalse();
    }
}
