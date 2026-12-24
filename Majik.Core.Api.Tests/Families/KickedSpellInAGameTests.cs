using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 601.2b, 702.33g: the kicker is announced before targets, so a spell whose targets exist only when kicked is
/// offered and cast only that way.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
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
}
