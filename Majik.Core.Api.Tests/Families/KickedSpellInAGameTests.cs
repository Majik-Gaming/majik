using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 601.2b, 702.33g: the kicker is announced before targets, so a spell whose targets exist only when kicked is
/// offered and cast only that way.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("the artifact creature is both the spell's target and the selected sacrifice")]
public sealed class KickedSpellInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASpellWhoseOnlyTargetNeedsTheKickerIsOfferedKickedOnly(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var giant = game.Place(game.Bob, "Hill Giant", ZoneType.Battlefield);
        var card = game.Place(game.Alice, "Tear Asunder", ZoneType.Hand);
        game.AddMana(game.Alice, "GGBBB");

        (await game.CastAsync(game.Alice, card)).Should().BeFalse("no artifact or enchantment can be chosen unkicked");
        var kicker = PrintedCastCosts.Kicker(card)!;
        game.Script(game.Alice).QueueTargets([giant]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])))
            .Should().BeTrue("kicked, any nonland permanent may be chosen");
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData("Eject the Warp Core", 2)]
    [InlineData("Eject the Warp Core", 4)]
    [InlineData("Vayne's Treachery", 2)]
    [InlineData("Vayne's Treachery", 4)]
    [InlineData("Vicious Offering", 2)]
    [InlineData("Vicious Offering", 4)]
    public async Task ATargetCanAlsoPayTheKicker(string name, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var caster = game.Alice;
        var spell = Assert.IsAssignableFrom<Card>(game.Place(caster, name, ZoneType.Hand));
        var fodder = game.Place(caster, "Ornithopter");
        var otherCreature = game.Place(caster, "Grizzly Bears");
        var otherArtifact = game.Place(caster, "Mind Stone");
        game.AddMana(caster, spell.ManaCost);
        game.Script(caster).QueueTargets([fodder]);
        var offeredSacrifice = false;
        game.Script(caster).QueueChoice(candidates =>
        {
            offeredSacrifice = true;
            Assert.Same(fodder, Assert.Single(candidates, item => ReferenceEquals(item, fodder)));
            Assert.Contains(otherCreature, candidates);
            Assert.Equal(name != "Vicious Offering", candidates.Contains(otherArtifact));
            return [fodder];
        });

        var price = new KickerPayment(spell.Ref, 0, Assert.Single(spell.PrintedKickers));
        Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(spell, [], AdditionalCosts: [price])));
        Assert.Contains(fodder, Assert.Single(game.Script(caster).TargetRequestsSeen).LegalCandidates);
        Assert.True(offeredSacrifice);
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(ZoneType.Battlefield, otherCreature.Zone);
        Assert.Equal(ZoneType.Battlefield, otherArtifact.Zone);
    }
}
