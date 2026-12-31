using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticKeywordGrantInAGameTests
{
    // Blade of Selves (2015-11-04): a copy does not inherit Equipment or its grant. With one opponent no copies are made.
    // CR 702.116b: two copies of the granted ability trigger separately.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachBladeOfSelvesGivesItsOwnMyriadTrigger(int seats)
    {
        const string name = "Blade of Selves";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        // Play the printed equip ability even when the generator cannot yet read the static line.
        var definition = DefinitionGenerator.Generate(row).Card?.Definition
            ?? CardDefinition.Artifact(name, "{2}").WithSubtypes(CardSubtype.Equipment)
                .WithAbility(new EquipDef("{4}")).Build();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            definitions: new Dictionary<string, CardDefinition> { [name] = definition });
        var attacker = (Creature)game.Place(game.Alice, "Siege Mastodon");
        game.SetTurn(game.Alice);
        attacker.ClearSummoningSickness();

        for (var i = 0; i < 2; i++)
        {
            var blade = (Permanent)game.Place(game.Alice, name);
            game.AddMana(game.Alice, "4");
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(blade.Abilities.OfType<EquipActivatedAbility>()), attacker));
            await game.ResolveAsync();
        }

        var script = game.Script(game.Alice);
        var triggers = 0;
        script.QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        for (var i = 0; i < 2 * (seats - 2); i++) script.QueueYesNo(true);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            triggers = game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(a => a.KeywordName == Myriad.Keyword);
            return PriorityAction.Pass;
        });

        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, triggers);
        Assert.Equal(life[game.Bob] - 3, game.Bob.LifeTotal);
        foreach (var opponent in game.Players.Skip(2)) Assert.Equal(life[opponent] - 6, opponent.LifeTotal);
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.GetCards(), card => card is Permanent { IsToken: true });
    }

    // Adventures in the Forgotten Realms release notes: when a permanent has two wards, each asks for its own payment.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AnAnkhegKeepsItsOwnWardAlongsideTheOtherAnkhegsWard(int seats, bool payBoth)
    {
        using var game = GrantTable(seats, "Giant Ankheg");
        var target = (Creature)game.Place(game.Bob, "Giant Ankheg");
        var giver = game.Place(game.Bob, "Giant Ankheg");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, payBoth ? "4R" : "2R");
        game.Script(game.Alice).QueueYesNo(true);
        if (payBoth) game.Script(game.Alice).QueueYesNo(true);
        var counters = game.Record<SpellCounteredEvent>();

        Assert.True(await game.CastAsync(game.Alice, shock, target));
        await game.ResolveAsync();

        Assert.Equal(payBoth ? 2 : 0, target.Damage);
        Assert.Equal(payBoth ? 0 : 1, counters.Count);
        Assert.Equal(2, target.Abilities.OfType<KeywordAbility>().Count(ability => ability.Keyword == "Ward" && ability.Arg == 2));
        using var scope = game.Game.EnterScope();
        game.Leave(giver, ZoneType.Graveyard);
        Assert.Single(target.Abilities.OfType<KeywordAbility>(), ability => ability.Keyword == "Ward");
    }

    // CR 702.16b, 702.16c, 704.5m. The rule holds for creatures of every player.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AbsoluteGraceMakesAnExistingBlackAuraFallOffAndPreventsNewBlackTargets(int seats)
    {
        using var game = GrantTable(seats, "Absolute Grace");
        var target = (Creature)game.Place(game.Bob, "Siege Mastodon");
        var aura = game.Place(game.Alice, "Dead Weight", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");
        Assert.True(await game.CastAsync(game.Alice, aura, target));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, aura.Zone);

        var grace = game.Place(game.Alice, "Absolute Grace");
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        var black = game.Place(game.Alice, "Disfigure", ZoneType.Hand);
        game.AddMana(game.Alice, "B");
        Assert.False(Targetability.CanTarget(target, game.Alice, black));

        using var scope = game.Game.EnterScope();
        game.Leave(grace, ZoneType.Graveyard);
        Assert.True(await game.CastAsync(game.Alice, black, target));
    }

    // CR 603.10a, 702.79a. Persist sees its own grant immediately before simultaneous deaths.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScarecrowPersistsWhenTheCreatureEnablingItsPersistDiesWithIt(int seats)
    {
        const string name = "Rattleblaze Scarecrow";
        using var game = GrantTable(seats, name);
        var scarecrow = (Creature)game.Place(game.Alice, name);
        var enabler = game.Place(game.Alice, "Walking Corpse");
        game.SetTurn(game.Bob);
        for (var sweep = 0; sweep < 2; sweep++)
        {
            var verdict = game.Place(game.Bob, "Day of Judgment", ZoneType.Hand);
            game.AddMana(game.Bob, "2WW");
            Assert.True(await game.CastAsync(game.Bob, verdict));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, enabler.Zone);
            Assert.Equal(sweep == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, scarecrow.Zone);
            if (sweep == 0)
            {
                Assert.Equal(1, scarecrow.Counters.Count(Majik.Core.Counters.CounterType.MinusOneMinusOne));
                enabler = game.Place(game.Alice, "Walking Corpse");
            }
        }
    }

    private static TestGame GrantTable(int seats, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var definition = DefinitionGenerator.Generate(row);
        Assert.True(definition.Card is not null, string.Join(Environment.NewLine, definition.Refusals));
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            definitions: new Dictionary<string, CardDefinition> { [name] = definition.Card!.Definition });
    }
}