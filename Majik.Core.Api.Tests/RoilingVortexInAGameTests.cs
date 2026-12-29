using System.Collections.Immutable;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

public sealed class RoilingVortexInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachUpkeepDealsDamageToTheActiveSeatFromTheEnchantment(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var vortex = game.Place(game.Alice, "Roiling Vortex");
        var endure = game.Place(game.Bob, "Endure", ZoneType.Hand);
        game.AddMana(game.Bob, endure.ManaCost);
        (await game.CastAsync(game.Bob, endure)).Should().BeTrue();
        await game.ResolveAsync();
        var damage = game.Record<DamageDealtEvent>();

        foreach (var player in game.Players)
        {
            game.SetTurn(player);
            await game.BeginStepAsync(StepStateType.Upkeep);
        }

        damage.Select(hit => hit.TargetPlayer).Should().Equal(game.Players.Where(player => player != game.Bob));
        damage.Should().OnlyContain(hit => hit.SourceCard == vortex);
        damage.Should().OnlyContain(hit => hit.Amount == 1);
        game.Bob.LifeTotal.Should().Be(20);
    }

    // CR 102.3, 109.5, 113.7a, 119.7, 514.2, 707.10.
    [Theory]
    [InlineData(2, false, false, false)]
    [InlineData(4, false, false, false)]
    [InlineData(4, true, false, false)]
    [InlineData(4, true, true, false)]
    [InlineData(4, true, false, true)]
    public Task LifeGainProhibitionUsesTheAbilityControllersOpponents(
        int seats, bool teams, bool changeControl, bool copy) =>
        PlayLifeProhibition("Roiling Vortex", seats, teams, changeControl, copy);

    internal static async Task PlayLifeProhibition(string name, int seats, bool teams, bool changeControl, bool copy)
    {
        var assignments = teams ? ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1) : null;
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: seats == 4 ? new() : null,
            dave: seats == 4 ? new() : null, seatTeams: assignments);
        var vortex = (Permanent)game.Place(game.Alice, name);
        foreach (var player in game.Players) game.Place(player, "Soul Warden");
        var activator = changeControl ? game.Carol : game.Alice;
        if (changeControl) vortex.ChangeController(activator);
        var allyTeam = changeControl || copy ? game.Players.Skip(2).ToArray() : game.Players.Take(teams ? 2 : 1).ToArray();
        var activation = vortex.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(activator, ((ManaCostCost)activation.Costs.Single()).Description);
        (await game.ActivateAsync(activator, activation)).Should().BeTrue();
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

    // CR 603.4, 707.10. A copied trigger retains both the paid receipt and the original caster.
    [Fact]
    public async Task CopiedZeroManaTriggerStillHitsTheCasterAfterTheSourceLeaves()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var vortex = game.Place(game.Bob, "Roiling Vortex");
        var card = game.Place(game.Alice, "Ornithopter", ZoneType.Hand);
        var damage = game.Record<DamageDealtEvent>();
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await Families.SelfCastEventGame.CopyTrigger(game, game.Carol);
        game.Leave(vortex, ZoneType.Graveyard);

        await game.ResolveAsync();

        damage.Should().HaveCount(2).And.OnlyContain(hit => hit.Amount == 5
            && hit.TargetPlayer == game.Alice && hit.SourceCard == vortex);
        game.Alice.LifeTotal.Should().Be(10);
        game.Players.Skip(1).Should().OnlyContain(player => player.LifeTotal == 20);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BotsUseTheActivationForAnOpponentsPendingGain(bool clientBot, bool ally)
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        var vortex = game.Place(game.Alice, "Roiling Vortex");
        var activation = vortex.Abilities.OfType<ActivatedAbility>().Single();
        game.Place(game.Alice, "Mountain");
        var gainer = ally ? game.Bob : game.Carol;
        game.SetTurn(gainer);

        using var scope = game.Game.EnterScope();
        var bot = clientBot
            ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Burn", PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        (await bot.ChoosePriorityActionAsync(game.Context(game.Alice)))
            .Should().NotBeOfType<PriorityAction.ActivateAbility>();
        var nectar = game.Place(gainer, "Sacred Nectar", ZoneType.Hand);
        game.AddMana(gainer, "1W");
        (await game.CastAsync(gainer, nectar)).Should().BeTrue();

        var choice = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (ally)
            choice.Should().NotBeOfType<PriorityAction.ActivateAbility>();
        else
        {
            choice.Should().BeOfType<PriorityAction.ActivateAbility>().Which.Ability.Should().BeSameAs(activation);
            (await game.ActAsync(game.Alice, choice)).Should().BeTrue();
        }
        await game.ResolveAsync();
        gainer.LifeTotal.Should().Be(ally ? 24 : 20);
    }

    // CR 109.5, 119.7. The gain belongs to the player the spell names, not to its controller.
    [Theory]
    [InlineData(2, 3, true)]
    [InlineData(2, 1, false)]
    [InlineData(1, 2, true)]
    [InlineData(1, 1, false)]
    public async Task ABotStopsAGainByTheSeatTheSpellNames(int caster, int named, bool activates)
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        game.Place(game.Alice, "Roiling Vortex");
        game.Place(game.Alice, "Mountain");
        var (controller, recipient) = (game.Players[caster], game.Players[named]);
        game.SetTurn(controller);
        var balm = game.Place(controller, "Soothing Balm", ZoneType.Hand);
        game.AddMana(controller, "1W");
        (await game.CastAsync(controller, balm, recipient)).Should().BeTrue();

        using var scope = game.Game.EnterScope();
        var choice = await new HeuristicBotAgent().ChoosePriorityActionAsync(game.Context(game.Alice));
        (choice is PriorityAction.ActivateAbility).Should().Be(activates);
        if (activates) (await game.ActAsync(game.Alice, choice)).Should().BeTrue();
        await game.ResolveAsync();

        recipient.LifeTotal.Should().Be(activates ? 20 : 25);
    }

    // CR 119.7, 701.10c, 702.26b. A resolved prohibition survives phasing and a second one can cover the other team.
    [Fact]
    public async Task OverlappingProhibitionsStopALifeExchangeUntilCleanup()
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new(), dave: new(), seatTeams: teams);
        var sources = new[] { game.Alice, game.Carol }.Select(player => (Permanent)game.Place(player, "Roiling Vortex")).ToArray();
        foreach (var source in sources)
        {
            var player = source.Controller!;
            game.AddMana(player, "R");
            (await game.ActivateAsync(player, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
            await game.ResolveAsync();
            source.SetPhasedStatus(new(player.Id));
        }
        game.Alice.LoseLife(5);
        var life = game.Record<LifeChangedEvent>();

        Fx.ExchangeLifeTotals(game.Alice, game.Carol);

        life.Should().BeEmpty();
        (game.Alice.LifeTotal, game.Carol.LifeTotal).Should().Be((15, 20));
        foreach (var source in sources)
        {
            source.SetPhasedStatus(null);
            game.Leave(source, ZoneType.Exile);
        }
        await game.RunTurnAsync(game.Alice);
        Fx.ExchangeLifeTotals(game.Alice, game.Carol);
        (game.Alice.LifeTotal, game.Carol.LifeTotal).Should().Be((20, 15));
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
