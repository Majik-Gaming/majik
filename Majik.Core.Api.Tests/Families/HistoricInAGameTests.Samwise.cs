using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HistoricInAGameTests
{
    // CR 601.2c, 601.2h, 602.2b: the person names the card first, then sees every Food and picks which three to pay with.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APersonNamesTheHistoricCardAndThenPicksWhichThreeFoods(int seats)
    {
        var alice = new Seat(Battlefield: ["Samwise Gamgee"], Graveyard: ["Mind Stone", "Grizzly Bears", "Isamaru, Hound of Konda"]);
        var table = seats == 4 ? LiveTable.Create(alice, new Seat(), new Seat(), new Seat()) : LiveTable.Create(alice, new Seat());
        var you = table.Alice;
        for (var i = 0; i < 4; i++) TokenFactory.CreateFood(you, table.Facade.Zones);
        var foods = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
        foods.Should().HaveCount(4);
        var sam = (Permanent)table.In(you, ZoneType.Battlefield, "Samwise Gamgee");
        var ability = sam.Abilities.OfType<ActivatedAbility>().Single();
        var legend = table.In(you, ZoneType.Graveyard, "Isamaru, Hound of Konda");
        var asked = new List<string>();
        table.TargetAnswer = prompt =>
        {
            asked.Add("target");
            prompt.Candidates!.Select(card => card.Name).Should().BeEquivalentTo(["Mind Stone", "Isamaru, Hound of Konda"]);
            return new ChooseTargetsCommand([legend.InstanceId]);
        };
        table.ChoiceAnswer = prompt =>
        {
            asked.Add("Foods");
            foods.Should().OnlyContain(food => food.Zone == ZoneType.Battlefield, "nothing is paid before the answer");
            (prompt.ChoiceView!.Min, prompt.ChoiceView.Max).Should().Be((3, 3));
            prompt.Candidates!.Select(card => card.InstanceId).Should().BeEquivalentTo(foods.Select(food => food.InstanceId));
            return new ChoiceCommand(prompt.ChoiceView.Kind, [.. foods[1..].Select(food => food.InstanceId)]);
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(sam.InstanceId, ability.Id)));

        table.Problems.Should().BeEmpty();
        asked.Should().Equal("target", "Foods");
        foods[0].Zone.Should().Be(ZoneType.Battlefield, "the person kept this one");
        foods[1..].Should().OnlyContain(food => food.Zone != ZoneType.Battlefield);
        legend.Zone.Should().Be(ZoneType.Hand);
        table.In(you, ZoneType.Graveyard, "Mind Stone").Should().NotBeNull();
    }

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
