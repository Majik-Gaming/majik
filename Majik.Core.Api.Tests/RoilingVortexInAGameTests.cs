using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

public sealed class RoilingVortexInAGameTests
{
    // CR 102.3, 109.5, 113.7a, 119.7, 514.2, 707.10.
    [Theory]
    [InlineData(2, false, false, false)]
    [InlineData(4, false, false, false)]
    [InlineData(4, true, false, false)]
    [InlineData(4, true, true, false)]
    [InlineData(4, true, false, true)]
    public async Task LifeGainProhibitionUsesTheAbilityControllersOpponents(
        int seats, bool teams, bool changeControl, bool copy)
    {
        var assignments = teams ? ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1) : null;
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: seats == 4 ? new() : null,
            dave: seats == 4 ? new() : null, seatTeams: assignments);
        var vortex = (Permanent)game.Place(game.Alice, "Roiling Vortex");
        foreach (var player in game.Players) game.Place(player, "Soul Warden");
        var activator = changeControl ? game.Carol : game.Alice;
        if (changeControl) vortex.ChangeController(activator);
        var allyTeam = changeControl || copy ? game.Players.Skip(2).ToArray() : game.Players.Take(teams ? 2 : 1).ToArray();
        game.AddMana(activator, "R");
        (await game.ActivateAsync(activator, vortex.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        if (copy)
        {
            var original = (StackActivation)game.Services.Stack.Top!;
            OntoTheStack.CopyActivation(game.Services.Stack, original, game.Carol, game.Services.EventBus);
            game.AddMana(game.Bob, "1U");
            var stifle = game.Place(game.Bob, "Stifle", ZoneType.Hand);
            (await game.CastAsync(game.Bob, stifle, original)).Should().BeTrue();
        }

        game.Leave(vortex, ZoneType.Graveyard);
        await game.ResolveAsync();

        var life = game.Record<LifeChangedEvent>();
        await EnterCreature(game);
        game.Players.Select(player => player.LifeTotal)
            .Should().Equal(game.Players.Select(player => allyTeam.Contains(player) ? 21 : 20));
        life.Should().OnlyContain(e => e.NewLife == 21 && allyTeam.Contains(e.Player));
        life.Select(e => e.Player).Should().BeEquivalentTo(allyTeam);

        await game.RunTurnAsync(game.Alice);
        game.SetTurn(game.Alice, turn: 3);
        await EnterCreature(game);
        game.Players.Select(player => player.LifeTotal)
            .Should().Equal(game.Players.Select(player => allyTeam.Contains(player) ? 22 : 21));
    }

    private static async Task EnterCreature(TestGame game)
    {
        var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, creature)).Should().BeTrue();
        await game.ResolveAsync();
    }

    // CR 118.9, 601.2f, 601.2h, 702.51.
    [Theory]
    [InlineData("zero", 0)]
    [InlineData("convoke", 0)]
    [InlineData("free", 0)]
    [InlineData("taxed", 1)]
    public async Task OnlySpellsCastWithNoManaSpentCauseDamage(string price, int manaSpent)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Bob, "Roiling Vortex");
        if (price == "taxed") game.Place(game.Bob, "Sphere of Resistance");
        if (manaSpent > 0) game.AddMana(game.Alice, "C");

        var card = price switch
        {
            "zero" => game.Place(game.Alice, "Ornithopter", ZoneType.Hand),
            "convoke" => game.Place(game.Alice, "Venerated Loxodon", ZoneType.Hand),
            _ => game.Place(game.Alice, "Hill Giant", ZoneType.Exile),
        };
        if (price == "convoke")
        {
            for (var i = 0; i < 5; i++) game.Place(game.Alice, "Savannah Lions");
            game.Script(game.Alice).QueueChoice(options => options);
        }

        if (price is "free" or "taxed")
        {
            ExilePlayPermission.Grant(card, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
            var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, 1).Single(offer => offer.Card == card).Cost;
            (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: way))).Should().BeTrue();
        }
        else
        {
            (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        }

        game.Services.Stack.GetAll().OfType<Spell>().Single(spell => spell.Card == card)
            .ManaSpent.Total.Should().Be(manaSpent);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(manaSpent == 0 ? 15 : 20);
        game.Players.Skip(1).Should().OnlyContain(player => player.LifeTotal == 20);
    }
}
