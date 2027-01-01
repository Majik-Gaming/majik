using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 615.7, 601.2d: shields of the next N damage take exactly what they say, from whatever source, and until the
/// turn ends; a turn's damage is prevented beside another instruction.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class DamagePreventionInAGameTests
{
    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains", "Plains"]);
        return new(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    // What a hit of 100 would lose to the shields on this recipient now. Nothing is dealt.
    private static int Shield(TestGame game, object recipient, bool combat = false)
    {
        using var scope = game.Game.EnterScope();
        return DamageShieldWords.Prevented(game, recipient, combat);
    }

    // The total taken by every shield on this recipient from a source of the caller's.
    private static int From(TestGame game, Permanent source, object recipient, bool combat)
    {
        using var scope = game.Game.EnterScope();
        return 3 - PrintedModeOutcome.Dealt(game, source, recipient, combat);
    }

    private static Task<Card> Cast(TestGame game, string name, string mana, params object[] targets)
    {
        game.Script(game.Alice).QueueTargets(targets);
        return ScenarioKit.Cast(game, game.Alice, name, mana);
    }

    // CR 702.33a: the printed cost does not pay the kicker, mana or a sacrifice.
    private static async Task CastKicked(TestGame game, string name, string mana, bool kicked, params object[] targets)
    {
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueTargets(targets);
        IAdditionalCost[] kicker = !kicked ? [] : PrintedCastCosts.Kicker(card) is { } printed
            ? [printed] : [new KickerPayment(card.Ref, 0, Assert.Single(card.PrintedKickers))];
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: kicker)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADividedShield_TakesExactlyEachShare_UntilTheTurnEnds(int seats)
    {
        using var game = NewGame(seats);
        var foe = game.Players[^1];
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, foe, "Hill Giant");
        game.Script(game.Alice).QueueDamageDivision((total, targets) =>
        {
            Assert.Equal(5, total);
            Assert.Equal(new object[] { mine, game.Alice, theirs }, targets);
            return [2, 2, 1];
        });

        await Cast(game, "Remedy", "1W", mine, game.Alice, theirs);
        await game.ResolveAsync();

        Assert.Equal((2, 2, 1, 0), (Shield(game, mine), Shield(game, game.Alice), Shield(game, theirs), Shield(game, foe)));
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", mine);
        await game.ResolveAsync();
        Assert.Equal((0, 0), (mine.MarkedDamage, Shield(game, mine)));

        // CR 514.2: what is left ends with the turn.
        await game.RunTurnAsync(game.Alice);
        Assert.Equal((0, 0), (Shield(game, game.Alice), Shield(game, theirs)));
    }

    [Fact]
    public async Task TheShareOfATargetThatIsGone_IsLost_AndNoTargetAtAllDoesNothing()
    {
        using var game = NewGame(2);
        var gone = Put(game, game.Alice, "Grizzly Bears");
        var stays = Put(game, game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueDamageDivision(3, 2);
        await Cast(game, "Remedy", "1W", gone, stays);
        ScenarioKit.Leave(game, gone, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal((2, 0), (Shield(game, stays), Shield(game, game.Alice)));

        var idle = await Cast(game, "Remedy", "1W");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, idle.Zone);
        Assert.Equal((2, 0), (Shield(game, stays), Shield(game, game.Bob)));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task PollenRemedy_DividesThree_OrSixWhenALandIsSacrificed(int seats, bool kicked)
    {
        using var game = NewGame(seats);
        var land = Put(game, game.Alice, "Plains");
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var total = kicked ? 6 : 3;
        if (kicked) game.Script(game.Alice).QueueChoice(_ => [land]);
        game.Script(game.Alice).QueueDamageDivision((offered, _) =>
        {
            Assert.Equal(total, offered);
            return [offered - 1, 1];
        });

        await CastKicked(game, "Pollen Remedy", "W", kicked, mine, game.Alice);
        await game.ResolveAsync();

        Assert.Equal((total - 1, 1), (Shield(game, mine), Shield(game, game.Alice)));
        Assert.Equal(kicked ? ZoneType.Graveyard : ZoneType.Battlefield, land.Zone);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 4)]
    public async Task OrimsTouch_ShieldsTwo_OrFourKicked_NeverSix(bool kicked, int shield)
    {
        using var game = NewGame(2);
        await CastKicked(game, "Orim's Touch", kicked ? "1W" : "W", kicked, game.Alice);
        await game.ResolveAsync();
        Assert.Equal(shield, Shield(game, game.Alice));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Radiance_ShieldsWhatSharesAColor_AndAColorlessTargetOnlyItself(int seats)
    {
        using var game = NewGame(seats);
        var apothecary = Put(game, game.Alice, "Wojek Apothecary");
        var green = Put(game, game.Alice, "Grizzly Bears");
        var theirGreen = Put(game, game.Players[^1], "Llanowar Elves");
        var red = Put(game, game.Players[^1], "Hill Giant");
        var colorless = Put(game, game.Alice, "Ornithopter");
        var ability = Assert.Single(apothecary.EffectiveAbilities.OfType<Abilities.ActivatedAbility>());

        Assert.True(await game.ActivateAsync(game.Alice, ability, green));
        await game.ResolveAsync();
        Assert.Equal((1, 1, 0, 0, 0), (Shield(game, green), Shield(game, theirGreen), Shield(game, red),
            Shield(game, colorless), Shield(game, apothecary)));

        apothecary.Untap();
        Assert.True(await game.ActivateAsync(game.Alice, ability, colorless));
        await game.ResolveAsync();
        Assert.Equal((1, 1, 0), (Shield(game, colorless), Shield(game, green), Shield(game, apothecary)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachCreatureYouControl_IsShieldedAsItResolves_AndALaterOneIsNot(int seats)
    {
        using var game = NewGame(seats);
        var bearer = Put(game, game.Alice, "Samite Censer-Bearer");
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "W");
        var ability = Assert.Single(bearer.EffectiveAbilities.OfType<Abilities.ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        var later = Put(game, game.Alice, "Hill Giant");

        Assert.Equal((1, 0, 0, 0), (Shield(game, mine), Shield(game, theirs), Shield(game, later), Shield(game, game.Alice)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheShieldOfDomain_AndOfX_AreCountedAsTheyResolve(int seats)
    {
        using var game = NewGame(seats);
        var pilgrim = Put(game, game.Alice, "Samite Pilgrim");
        Put(game, game.Alice, "Plains");
        Put(game, game.Alice, "Island");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        Assert.True(await game.ActivateAsync(game.Alice,
            Assert.Single(pilgrim.EffectiveAbilities.OfType<Abilities.ActivatedAbility>()), bears));
        await game.ResolveAsync();
        Assert.Equal(2, Shield(game, bears));

        var panacea = Put(game, game.Alice, "Panacea");
        game.AddMana(game.Alice, "CCCCCC");
        game.Script(game.Alice).QueueX(3);
        Assert.True(await game.ActivateAsync(game.Alice,
            Assert.Single(panacea.EffectiveAbilities.OfType<Abilities.ActivatedAbility>()), game.Alice));
        await game.ResolveAsync();
        Assert.Equal(3, Shield(game, game.Alice));
        Assert.Equal(0, game.Alice.ManaPool.Total);
    }

    [Theory]
    [InlineData(2, "Blunt the Assault", "3G")]
    [InlineData(4, "Blunt the Assault", "3G")]
    [InlineData(2, "Fog of War", "2G")]
    [InlineData(4, "Fog of War", "2G")]
    public async Task LifeForEachCreature_AndNoCombatDamageForTheTurn(int seats, string card, string mana)
    {
        using var game = NewGame(seats);
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var small = Put(game, game.Players[^1], "Grizzly Bears");
        var big = Put(game, game.Players[^1], "Colossal Dreadmaw");
        var life = game.Alice.LifeTotal;

        await Cast(game, card, mana);
        await game.ResolveAsync();
        var later = Put(game, game.Players[^1], "Hill Giant");

        Assert.Equal(life + 3, game.Alice.LifeTotal);
        Assert.Equal(3, From(game, small, game.Alice, combat: true));
        Assert.Equal(3, From(game, later, mine, combat: true));
        Assert.Equal(0, From(game, later, mine, combat: false));
        // Fog of War stops only what has power 3 or less (CR 611.2c).
        Assert.Equal(card == "Fog of War" ? 0 : 3, From(game, big, game.Alice, combat: true));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RiotControl_CountsOpposingCreatures_AndShieldsOnlyItsCaster(int seats)
    {
        using var game = NewGame(seats);
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, game.Players[^1], "Grizzly Bears");
        // A creature for every opponent, so that counting one opponent's is not enough.
        foreach (var opponent in game.Players.Skip(1)) Put(game, opponent, "Hill Giant");
        var life = game.Alice.LifeTotal;

        await Cast(game, "Riot Control", "2W");
        await game.ResolveAsync();

        // The Bears and one Hill Giant for each of the other seats.
        Assert.Equal(life + seats, game.Alice.LifeTotal);
        Assert.Equal((3, 3), (From(game, theirs, game.Alice, combat: true), From(game, theirs, game.Alice, combat: false)));
        Assert.Equal(0, From(game, theirs, mine, combat: true));
        Assert.Equal(0, From(game, mine, game.Players[^1], combat: true));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EnergyArc_UntapsThemAndStopsTheirCombatDamageBothWays(int seats)
    {
        using var game = NewGame(seats);
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, game.Players[^1], "Hill Giant");
        var other = Put(game, game.Players[^1], "Colossal Dreadmaw");
        mine.Tap();
        theirs.Tap();
        other.Tap();

        await Cast(game, "Energy Arc", "WU", mine, theirs);
        await game.ResolveAsync();

        Assert.Equal((false, false, true), (mine.IsTapped, theirs.IsTapped, other.IsTapped));
        Assert.Equal((3, 3), (From(game, mine, game.Players[^1], combat: true), From(game, other, theirs, combat: true)));
        Assert.Equal((0, 0), (From(game, other, mine, combat: false), From(game, other, game.Alice, combat: true)));
    }

    // CR 601.2d — the seat is asked to divide a shield in words that say prevent, not deal.
    [Fact]
    public async Task TheDivisionPromptSaysThatItPrevents()
    {
        var table = LiveTable.Create(
            new Seat(Battlefield: ["Plains", "Plains", "Grizzly Bears", "Llanowar Elves"], Hand: ["Remedy"]), new Seat());
        var bears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var elves = table.In(table.Alice, ZoneType.Battlefield, "Llanowar Elves");
        var remedy = table.In(table.Alice, ZoneType.Hand, "Remedy");
        var asked = new List<PromptDto>();
        table.TargetAnswer = _ => new ChooseTargetsCommand([bears.InstanceId, elves.InstanceId]);
        table.DivisionAnswer = prompt =>
        {
            asked.Add(prompt);
            return new ChooseDamageDivisionCommand(
                [new DamageDivisionAllocationDto(bears.InstanceId, 3), new DamageDivisionAllocationDto(elves.InstanceId, 2)]);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(remedy)), maxTurns: 1);

        Assert.Empty(table.Problems);
        var prompt = Assert.Single(asked);
        Assert.Equal("Prevent 5 damage: divide it", prompt.Label);
        Assert.Equal((true, false, 5),
            (prompt.DamageDivisionView!.Prevents, prompt.DamageDivisionView.Combat, prompt.DamageDivisionView.TotalDamage));
    }
}
