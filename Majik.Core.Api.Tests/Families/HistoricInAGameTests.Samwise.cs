using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HistoricInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SamwiseMakesFoodAndPaysThreeForTheChosenHistoricCard(int seats, bool leavesAndReturns)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var sam = await game.EnterAsync(you, "Samwise Gamgee");
        await game.ResolveAsync();
        Food().Should().BeEmpty("Samwise does not watch his own entry");

        await game.EnterAsync(game.Bob, "Grizzly Bears");
        var original = Put(game, you);
        TokenFactory.CreateCopies(original, you, 1, game.Services.Zones);
        await game.ResolveAsync();
        Food().Should().BeEmpty("the entrant has to be another nontoken creature you control");

        var chosen = game.Place(you, "Boseiju, Who Endures", ZoneType.Graveyard);
        var artifact = game.Place(you, "Mind Stone", ZoneType.Graveyard);
        var spell = game.Place(you, "Isildur's Fateful Strike", ZoneType.Graveyard);
        var bears = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Mind Stone", ZoneType.Graveyard);
        var ability = sam.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Subject;

        for (var i = 0; i < 2; i++)
        {
            await game.EnterAsync(you, "Grizzly Bears");
            await game.ResolveAsync();
        }
        Food().Should().HaveCount(2);
        (await game.ActivateAsync(you, ability)).Should().BeFalse("two Foods cannot pay for the return");
        await game.EnterAsync(you, "Grizzly Bears");
        await game.ResolveAsync();
        var paid = Food();
        paid.Should().HaveCount(3);

        var targets = ability.TargetRequests.Should().ContainSingle().Subject.Spec;
        TargetEvaluator.Candidates(targets, game.Context(you), new TargetChooser(you, sam))
            .Should().BeEquivalentTo([chosen, artifact, spell]);
        game.Script(you).QueueChoice(_ => [.. paid]);
        (await game.ActivateAsync(you, ability, chosen)).Should().BeTrue();
        Food().Should().BeEmpty("the three distinct Foods were paid at activation");

        if (leavesAndReturns)
        {
            using var scope = game.Game.EnterScope();
            var old = chosen.Ref;
            game.Services.Zones.MoveCard(chosen, ZoneType.Graveyard, ZoneType.Exile);
            game.Services.Zones.MoveCard(chosen, ZoneType.Exile, ZoneType.Graveyard);
            chosen.Ref.Should().NotBe(old);
        }

        await game.ResolveAsync();
        chosen.Zone.Should().Be(leavesAndReturns ? ZoneType.Graveyard : ZoneType.Hand);
        artifact.Zone.Should().Be(ZoneType.Graveyard);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Graveyard);

        Permanent[] Food() => [.. you.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(card => card.IsToken && card.HasSubtype(CardSubtype.Food))];
    }
}
