using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

// CR 101.2, 113.7a, 118.12a, 400.7, 603.2c, 608.2h, 701.6a: what the games of the printed lines leave out: who is asked, what is
// countered, and what is left to do when the source has gone.
public sealed partial class BecomesTheTargetInAGameTests
{
    private static Permanent Stolen(TestGame game, Permanent permanent, Player by)
    {
        permanent.ChangeController(by);
        return permanent;
    }

    // CR 701.6a, 113.7a: a triggered ability is countered, and its source stays as it is.
    [Theory]
    [InlineData(2, "Frost Titan")]
    [InlineData(4, "Frost Titan")]
    [InlineData(2, "Diffusion Sliver")]
    [InlineData(4, "Diffusion Sliver")]
    [InlineData(2, "Jetting Glasskite")]
    [InlineData(4, "Jetting Glasskite")]
    public async Task ATriggeredAbilityThatAimsIsCounteredAndItsSourceStays(int seats, string name)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var watcher = Put(game, you, name);
        game.SetTurn(them);

        game.Script(them).QueueNextTargets([watcher]);
        if (name != "Jetting Glasskite")
        {
            game.AddMana(them, "UU");
            game.Script(them).QueueYesNo(false);
        }
        var war = (Permanent)game.Enter(them, "Man-o'-War");
        await game.ResolveAsync();

        Assert.True(watcher.IsPresentOnBattlefield);
        Assert.True(war.IsPresentOnBattlefield);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    // CR 101.2: it can't be countered, was still the first aim of the turn, and so the next one goes through.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASpellThatCannotBeCounteredStaysAndStillWasTheFirst(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var flier = Put(game, you, "Jetting Glasskite");
        game.SetTurn(them);

        await CastAndResolve(game, them, "Heated Debate", flier);
        Assert.Equal(ZoneType.Graveyard, flier.Zone);

        var next = Put(game, you, "Glyph Keeper");
        next.Counters.Add(CounterType.PlusOnePlusOne, 5);
        await CastAndResolve(game, them, "Heated Debate", next);
        Assert.Equal(4, next.MarkedDamage);
        await CastAndResolve(game, them, "Lightning Bolt", next);
        Assert.Equal(7, next.MarkedDamage);
    }

    // CR 707.10c, 115.7: a copy that gets it as a new target, and a target changed to it, aim at it too.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopiedSpellAimedAtTheGlasskiteIsCounteredAlone(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var flier = Put(game, you, "Jetting Glasskite");
        var bears = Put(game, you, "Grizzly Bears");
        game.SetTurn(them);

        var bolt = await Cast(game, them, "Lightning Bolt", bears);
        var twincast = game.Place(them, "Twincast", ZoneType.Hand);
        game.Script(them).QueueTargets([OnStack(game, bolt)]);
        game.Script(them).QueueTargets([flier]);
        game.Script(them).QueueYesNo(true);
        await Send(game, them, twincast);
        await game.ResolveAsync();

        Assert.Equal(0, flier.MarkedDamage);
        Assert.Equal(ZoneType.Graveyard, bears.Zone);
        await CastAndResolve(game, them, "Lightning Bolt", flier);
        Assert.Equal(3, flier.MarkedDamage);
    }

    // CR 118.12a, 603.2c: one payment for each Sliver that became a target, and for each Diffusion Sliver that watches.
    [Theory]
    [InlineData(2, 1, 2)]
    [InlineData(4, 1, 2)]
    [InlineData(2, 2, 4)]
    [InlineData(4, 2, 4)]
    public async Task EachDiffusionSliverAsksForEachSliver(int seats, int watchers, int asked)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Permanent sliver = null!;
        for (var i = 0; i < watchers; i++) sliver = Put(game, you, "Diffusion Sliver");
        var muscle = Put(game, you, "Muscle Sliver");
        game.SetTurn(them);

        // The last payment declined is enough to counter it, so as many as that are asked; the scripted player fails at one more.
        for (var i = 1; i <= asked; i++) game.Script(them).QueueYesNo(i < asked);
        await CastSlots(game, them, "Agony Warp", sliver, muscle);
        await game.ResolveAsync();
        Assert.True(muscle.IsPresentOnBattlefield);

        // Agony Warp resolves when every one is paid: -3/-0 to one and -0/-3 to the other.
        for (var i = 1; i <= asked; i++) game.Script(them).QueueYesNo(true);
        game.AddMana(them, "WWUUBBRRGG");
        await CastSlots(game, them, "Agony Warp", sliver, muscle);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, muscle.Zone);
    }

    // CR 118.12a, 605.3a: the land is tapped for the payment as the ability resolves; with no mana at all nobody is asked.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task TheAimerPaysFromLandsAndIsNotAskedWithoutMana(int seats, bool lands)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var titan = Put(game, you, "Frost Titan");
        for (var i = 0; i < 5; i++) Put(game, you, "Island");
        if (lands) for (var i = 0; i < 2; i++) Put(game, them, "Island");
        var murder = game.Place(them, "Murder", ZoneType.Hand);
        game.AddMana(them, "1BB");
        game.SetTurn(them);

        game.Script(them).QueueNextTargets([titan]);
        if (lands) game.Script(them).QueueYesNo(true);
        await Send(game, them, murder);
        await game.ResolveAsync();

        Assert.Equal(lands ? ZoneType.Graveyard : ZoneType.Battlefield, titan.Zone);
        Assert.Equal(lands ? 2 : 0, them.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsTapped));
        Assert.DoesNotContain(you.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsTapped);
    }

    // CR 603.2, 603.3a, 400.7: the turn counts an aim from before it changed hands, and not one at the object it was before.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheFirstAimOfTheTurnOutlivesAChangeOfControlButNotOfObject(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var flier = Put(game, you, "Jetting Glasskite");
        game.SetTurn(you);

        await CastAndResolve(game, them, "Giant Growth", flier);
        Assert.Equal(4, Power(flier));
        Stolen(game, flier, them);
        await CastAndResolve(game, you, "Giant Growth", flier);
        Assert.Equal(7, Power(flier));
        Stolen(game, flier, you);

        await CastAndResolve(game, you, "Cloudshift", flier);
        var back = Assert.Single(you.Zones.Battlefield.GetCards().OfType<Permanent>());
        await CastAndResolve(game, them, "Lightning Bolt", back);
        Assert.Equal(0, back.MarkedDamage);
    }

    // CR 608.2h, 701.21a: whoever aimed sacrifices, though the Runner has left; a land that is a creature now is still a land.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheAimerSacrificesALandEvenAfterTheRunnerLeft(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var runner = Put(game, you, "Lava Runner");
        var own = Put(game, you, "Mountain");
        var ogre = Put(game, them, "Grizzly Bears");
        game.SetTurn(them);

        // No land: nothing is sacrificed.
        await CastAndResolve(game, them, "Giant Growth", runner);
        Assert.True(ogre.IsPresentOnBattlefield);

        var arbor = Put(game, them, "Dryad Arbor");
        await Cast(game, them, "Giant Growth", runner);
        game.Services.Zones.MoveCard(runner, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, arbor.Zone);
        Assert.True(own.IsPresentOnBattlefield);
        Assert.True(ogre.IsPresentOnBattlefield);
    }

    // CR 113.7a, 400.7, 701.50c: an ability whose source is gone does what it still can.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASourceThatLeftStillDrawsConnivesAndMakesItsToken(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        for (var i = 0; i < 6; i++) game.Place(you, "Grizzly Bears", ZoneType.Library);
        game.SetTurn(you);

        async Task AimAndRemove(string name, Player aimer)
        {
            var source = Put(game, you, name);
            await Cast(game, aimer, "Giant Growth", source);
            game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Exile, source.Zone);
            Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(0, source.Counters.Count(CounterType.MinusOneMinusOne));
        }

        await AimAndRemove("Illuminator Virtuoso", you);
        Assert.Equal(5, you.Zones.Library.GetCards().Count());
        Assert.Equal(0, Hand(you));
        Assert.Single(you.Zones.Graveyard.GetCards(), card => card.Name == "Grizzly Bears");

        await AimAndRemove("Thorn Lieutenant", them);
        Assert.Single(Tokens(game, you));
        await AimAndRemove("Segmented Wurm", them);
        await AimAndRemove("Angelic Protector", them);
        await AimAndRemove("Task Force", them);
        await AimAndRemove("Mossdog", them);
        await AimAndRemove("Stormchaser Drake", you);
        Assert.Equal(1, Hand(you));
    }

    // CR 120.3, 301.5, 603.3a: the creature deals the damage, and its controller aims, whoever owns the Equipment.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLashedCreaturesControllerAimsItsLifelinkDamageOncePerLash(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var bearer = Put(game, you, "Vampire Nighthawk");
        var first = Put(game, them, "Livewire Lash");
        var second = Put(game, you, "Livewire Lash");
        first.AttachTo(bearer);
        second.AttachTo(bearer);
        var wurm = Put(game, them, "Craw Wurm");
        game.SetTurn(you);
        Assert.Equal(6, Power(bearer));

        // Deathtouch kills the Wurm, lifelink gains for the Nighthawk's controller, and each Lash fires.
        var life = Life(you);
        game.Script(you).QueueTargets([wurm]);
        game.Script(you).QueueTargets([them]);
        await Cast(game, them, "Giant Growth", bearer);
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        game.Services.Zones.MoveCard(first, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, wurm.Zone);
        Assert.Equal(18, Life(them));
        Assert.Equal(life + 4, Life(you));
    }

    // CR 603.2c: one spell that names it in two places aims once; "your first" is not spent by an opponent's or an older turn.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OneSpellThatNamesItThreeTimesIsOneAim(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var skirge = Put(game, you, "Tethered Skirge");
        var mancer = Put(game, you, "Retromancer");
        game.SetTurn(you);
        var life = Life(you);

        await CastSlots(game, you, "Seeds of Strength", skirge, skirge, mancer);
        await game.ResolveAsync();

        Assert.Equal(life - 1 - 3, Life(you));
        Assert.Equal(20, Life(them));
    }

    // CR 603.2, 113.3c: the Liege's ability is its controller's, and "that player" is the aimer, at a table with more opponents.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenLiegeTakesLifeFromItsFormerController(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var liege = Stolen(game, Put(game, you, "Ashenmoor Liege"), them);
        game.SetTurn(you);
        var life = game.Players.Select(Life).ToArray();

        await CastAndResolve(game, them, "Giant Growth", liege);
        Assert.Equal(life, game.Players.Select(Life).ToArray());
        await CastAndResolve(game, you, "Giant Growth", liege);
        Assert.Equal(life[0] - 4, Life(you));
        Assert.Equal(life.Skip(1), game.Players.Skip(1).Select(Life));
    }

    // CR 113.7, 603.2: a copy of the game keeps which ability aimed, and who.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopiedGameStillCountersTheAbilityThatAimed(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var flier = Put(game, you, "Jetting Glasskite");
        var mancer = Put(game, you, "Retromancer");
        game.SetTurn(you);
        await Cast(game, them, "Giant Growth", mancer);
        game.Script(them).QueueNextTargets([flier]);
        game.Enter(them, "Man-o'-War");
        // Man-o'-War's ability first, which then sets off the Glasskite's.
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        Assert.Equal(4, game.Services.Stack.GetAll().Count());

        var fork = PutCountersCostInAGameTests.Fork(PutCountersCostInAGameTests.Fork(game.Game).Game);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open())
            while (!fork.Game.Services.Stack.IsEmpty) await fork.Driver.PriorityRoundAsync();

        Assert.True(((Permanent)fork.State.CardMap[flier.InstanceId]).IsPresentOnBattlefield);
        Assert.Equal(6, Power((Permanent)fork.State.CardMap[mancer.InstanceId]));
        Assert.Equal(17, fork.Game.Players[^1].LifeTotal);
        Assert.Equal((3, 20), (Power(mancer), Life(them)));
        await game.ResolveAsync();
        Assert.True(flier.IsPresentOnBattlefield);
        Assert.Equal((6, 17), (Power(mancer), Life(them)));
    }

    // CR 606.3, 701.6a: a countered loyalty ability stays paid for, and the planeswalker stays.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALoyaltyAbilityThatAimsIsCounteredAndStaysPaid(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var flier = Put(game, you, "Jetting Glasskite");
        var bears = Put(game, them, "Grizzly Bears");
        var domri = (Permanent)await game.EnterAsync(them, "Domri, Anarch of Bolas");
        game.SetTurn(them);

        var minus = domri.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == -2);
        game.Script(them).QueueTargets([bears]);
        game.Script(them).QueueTargets([flier]);
        Assert.True(await game.ActAsync(them, new PriorityAction.ActivateLoyaltyAbility(minus, [])));
        await game.ResolveAsync();

        Assert.Equal((0, 0), (flier.MarkedDamage, bears.MarkedDamage));
        Assert.True(bears.IsPresentOnBattlefield);
        Assert.Equal(1, domri.Counters.Count(CounterType.Loyalty));
    }

    // CR 115.7: a target changed to the creature aims at it, and not before.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATargetChangedToTheLashedCreatureSetsItOff(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var first = Put(game, you, "Grizzly Bears");
        var skite = Put(game, you, "Spellskite");
        Put(game, you, "Livewire Lash").AttachTo(skite);
        game.SetTurn(them);

        var growth = await Cast(game, them, "Giant Growth", first);
        game.Script(you).QueueYesNo(true);
        await Activate(game, you, skite, OnStack(game, growth));
        Assert.Equal(20, Life(them));
        game.Script(you).QueueTargets([them]);
        await game.ResolveAsync();

        Assert.Equal(18, Life(them));
        Assert.Equal((2, 0 + 2 + 3), (Power(first), Power(skite)));
    }
}
