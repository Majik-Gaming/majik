using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The noun, the cost and the builder call of "Tap ... untapped ... you control" (<c>Majik-Gaming/majik#6325</c>).</summary>
public sealed class TapCostEffectWriterTests
{
    [Theory]
    [InlineData("an untapped creature you control", 1, false)]
    [InlineData("another untapped creature you control", 1, true)]
    [InlineData("two untapped Allies you control", 2, false)]
    [InlineData("two other untapped Elves you control", 2, true)]
    [InlineData("an untapped Merfolk you control", 1, false)]
    [InlineData("two untapped Merfolk you control", 2, false)]
    [InlineData("two untapped artifacts and/or creatures you control", 2, false)]
    [InlineData("an untapped nontoken artifact you control", 1, false)]
    [InlineData("an untapped legendary permanent you control", 1, false)]
    [InlineData("an untapped snow land you control", 1, false)]
    public void ACostPrintsBackAsItWasRead(string printed, int count, bool another)
    {
        var line = $"Tap {printed}";
        var cost = Grammar.Engine.Start().Read<CostDef>(NodeKind.Cost, new Phrase(line))
            .Should().BeOfType<CostDef.TapPermanents>().Subject;

        cost.Count.Should().Be(count);
        cost.ExcludeSource.Should().Be(another);
        Grammar.Engine.Start().Render(NodeKind.Cost, cost).Should().Be(line);
    }

    /// <summary>CR 601.2h: a permanent tapped by its own {T} is not also the permanent the noun names.</summary>
    [Fact]
    public void ASourceTappedByItsOwnSymbolIsNotTheOtherPermanent()
    {
        using var game = new TestGame();
        var elves = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        elves.ClearSummoningSickness();
        var frame = Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(
            "{T}, Tap an untapped creature you control: This creature gets +1/+1 until end of turn.",
            EmbeddedCardRepository.Shared.GetByName("Llanowar Elves")!, out _);
        var tap = frame!.Bind(elves, game.Alice).Costs.Single(cost => cost is ITapChoiceCost);

        tap.CanPay(game.Alice).Should().BeFalse("the only creature is the source, which its {T} taps");
        game.Place(game.Alice, "Grizzly Bears");
        tap.CanPay(game.Alice).Should().BeTrue();
    }

    [Theory]
    [InlineData("Tap an untapped nontoken you control")]
    [InlineData("Tap two untapped snow you control")]
    [InlineData("Tap an untapped creatures you control")]
    [InlineData("Tap two untapped creature you control")]
    [InlineData("Tap an untapped Allies you control")]
    [InlineData("Tap an untapped creature with flying you control")]
    [InlineData("Tap X untapped creatures you control")]
    [InlineData("Tap eleven untapped creatures you control")]
    [InlineData("Tap an untapped creature an opponent controls")]
    public void ANearMissIsNotRead(string line) =>
        Grammar.Engine.Start().Read<CostDef>(NodeKind.Cost, new Phrase(line)).Should().BeNull();

    /// <summary>CR 107.5: a source tapped by its own {T} is not also one of what "Tap an untapped ..." taps.</summary>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public void TheSourcesOwnTapExcludesIt(bool tapsSource, int eligible)
    {
        using var game = new TestGame();
        var player = game.Alice;
        var source = (Permanent)game.Place(player, "Grizzly Bears");
        game.Place(player, "Hill Giant");
        var costs = new List<CostDef> { new CostDef.TapPermanents(1, "creature") };
        if (tapsSource) costs.Insert(0, new CostDef.TapSelf());
        var ability = new ActivatedAbilityDef(new Seq<CostDef>(costs), default,
            new EffectDef.ModifyPt(Affected.ThisObject.ThisCreature, new QuantityDef.Fixed(1), new QuantityDef.Fixed(1),
                Core.Layers.DurationDef.UntilEndOfTurn), TimingDef.AnyTime).Bind(source, player);

        ability.Costs.OfType<ITapChoiceCost>().Single().EligibleToTap(player).Should().HaveCount(eligible);
    }

    [Theory]
    [InlineData("Scotty, Chief Engineer", "new CostDef.TapPermanents(1, \"artifact\")")]
    [InlineData("Black Oak of Odunos", "new CostDef.TapPermanents(1, \"creature\", excludeSource: true)")]
    [InlineData("Spurred Wolverine", "new CostDef.TapPermanents(2, \"Beasts\")")]
    public void TheWriterSpellsTheCost(string name, string expected)
    {
        var card = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!).Card;

        card.Should().NotBeNull();
        DefinitionSource.Write(card!).Should().Contain(expected);
    }
}
