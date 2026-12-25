using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The rules of several targets on real cards: different targets for one word "target" (CR 115.3), exact counts
/// against "up to" (CR 601.2c, 603.3d), what happens between choosing and resolving (CR 608.2b), and permanents moved
/// together (CR 603.2c, 603.10a).</summary>
public sealed class SeveralTargetsRulesInAGameTests
{
    private static TestGame Seats(int seats)
    {
        var game = new TestGame(bob: new(), carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static List<Permanent> Put(TestGame game, Player owner, params string[] names) =>
        [.. names.Select(name => (Permanent)game.Place(owner, name))];

    private static void Aim(TestGame game, params object[] targets) => game.Script(game.Alice).OtherTargets = _ => targets;

    private static void Do(TestGame game, Action act)
    {
        using var scope = game.Game.EnterScope();
        act();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ExpectsContainedFault]
    public async Task HexNeedsSixDifferentCreatures(int seats)
    {
        using var game = Seats(seats);
        var five = Put(game, game.Bob, "Grizzly Bears", "Grizzly Bears", "Hill Giant");
        five.AddRange(Put(game, game.Players[^1], "Hill Giant", "Craw Wurm"));
        var hex = game.Place(game.Alice, "Hex", ZoneType.Hand);
        game.AddMana(game.Alice, "{4}{B}{B}");
        TargetFeasibility.HasLegalTargets(game.Context(game.Alice).SpellDefinitions!(hex, game.Alice)!, game.Context(game.Alice), hex)
            .Should().BeFalse("so it is not offered");
        Aim(game, [.. five]);
        (await game.CastAsync(game.Alice, hex)).Should().BeFalse("five creatures are not six (CR 601.2c)");
        Aim(game, [.. five, five[0]]);
        (await game.CastAsync(game.Alice, hex)).Should().BeFalse("one creature is one target (CR 115.3)");
        hex.Zone.Should().Be(ZoneType.Hand);

        var mine = Put(game, game.Alice, "Grizzly Bears")[0];
        Aim(game, [.. five]);
        await FluentActions.Awaiting(() => game.CastAsync(game.Alice, hex)).Should().NotThrowAsync();
        hex.Zone.Should().Be(ZoneType.Hand, "five picks do not answer \"six target\"");
        Aim(game, [.. five, mine]);
        (await game.CastAsync(game.Alice, hex)).Should().BeTrue();
        await game.ResolveAsync();

        five.Append(mine).Should().OnlyContain(c => c.Zone == ZoneType.Graveyard);
    }

    // CR 608.2b: those still legal are destroyed, all at once: a creature that leaves with the others sees them go (CR 603.10a).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HexDestroysWhatIsStillLegal_AtOnce(int seats)
    {
        using var game = Seats(seats);
        var six = Put(game, game.Bob, "Zulaport Cutthroat", "Grizzly Bears", "Darksteel Myr", "Hill Giant", "Hill Giant", "Craw Wurm");
        var hex = game.Place(game.Alice, "Hex", ZoneType.Hand);
        game.AddMana(game.Alice, "{4}{B}{B}");
        Aim(game, [.. six]);
        (await game.CastAsync(game.Alice, hex)).Should().BeTrue();
        Do(game, () =>
        {
            // One left and came back (CR 400.7), one can't be targeted any more (CR 702.11b).
            game.Services.Zones.MoveCard(six[3], ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(six[3], ZoneType.Exile, ZoneType.Battlefield);
            game.Services.Effects.Register(AbilityEffects.Grant(six[4], "Hexproof"));
        });
        var life = game.Alice.LifeTotal;
        await game.ResolveAsync();

        six.Select(c => c.Zone).Should().Equal(ZoneType.Graveyard, ZoneType.Graveyard, ZoneType.Battlefield,
            ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(life - 3, "the Cutthroat saw itself and two others die together");
        hex.Zone.Should().Be(ZoneType.Graveyard);
    }

    // "Up to" with none, and "two target" with one: the trigger of the first resolves, the second is removed (CR 603.3d).
    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    public async Task SeaDrakeWithFewerThanTwoLandsAsksNothing(int seats, int lands)
    {
        using var game = Seats(seats);
        Put(game, game.Bob, "Forest", "Forest");
        var mine = Put(game, game.Alice, [.. Enumerable.Repeat("Island", lands)]);
        game.Enter(game.Alice, "Sea Drake");
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        mine.Should().OnlyContain(c => c.Zone == ZoneType.Battlefield);
    }

    // "Lands you control": one that changes controller is no longer legal, and a borrowed one goes to its own owner (CR 400.3).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SeaDrakeReturnsLandsYouStillControl_ToTheirOwners(int seats)
    {
        using var game = Seats(seats);
        var lands = Put(game, game.Alice, "Island", "Island", "Forest");
        var borrowed = Put(game, game.Players[^1], "Swamp")[0];
        Do(game, () => Control(borrowed, game.Alice));
        Aim(game, lands[0], borrowed);
        game.Enter(game.Alice, "Sea Drake");
        await game.ResolveAsync();

        var asked = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;
        (asked.MinTargets, asked.MaxTargets).Should().Be((2, 2));
        asked.LegalCandidates.Should().BeEquivalentTo([.. lands, borrowed]);
        (lands[0].Zone, borrowed.Zone).Should().Be((ZoneType.Hand, ZoneType.Hand));
        game.Players[^1].Zones.Hand.GetCards().Should().Contain(borrowed);

        Aim(game, lands[1], lands[2]);
        game.Enter(game.Alice, "Sea Drake");
        // The targets are named as the trigger goes on the stack; Bob has the land before it resolves.
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Control(lands[1], game.Bob);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        (lands[1].Zone, lands[2].Zone).Should().Be((ZoneType.Battlefield, ZoneType.Hand));
    }

    private static void Control(Permanent permanent, Player to) => permanent.ChangeController(to);

    // A token ceases to exist (CR 111.7); a commander goes to hand or, as its owner says, the command zone (CR 903.9b).
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ScornReturnsATokenAndACommander(int seats, bool command)
    {
        const string Hound = "Isamaru, Hound of Konda";
        static TestSeat Seat(string commander) => new(Deck: [.. Enumerable.Repeat("Plains", 10)], Commanders: [commander]);
        using var game = new TestGame(Seat("Krenko, Mob Boss"), Seat(Hound), seats > 2 ? Seat(Hound) : null,
            format: GameFormat.Commander, dave: seats > 3 ? Seat(Hound) : null);
        game.SetTurn(game.Alice);
        var hound = (Permanent)game.CommandersOf(game.Bob)[0];
        game.MoveOntoBattlefield(game.Bob, hound);
        var goblins = game.Place(game.Bob, "Krenko's Command", ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "{1}{R}");
        (await game.CastAsync(game.Bob, goblins)).Should().BeTrue();
        await game.ResolveAsync();
        game.SetTurn(game.Alice);
        var tokens = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken).ToList();
        tokens.Should().HaveCount(2);
        var scorn = game.Place(game.Alice, "Sea God's Scorn", ZoneType.Hand);
        game.AddMana(game.Alice, "{4}{U}{U}");
        Aim(game, hound, tokens[0]);
        game.Script(game.Bob).QueueYesNo(command);
        (await game.CastAsync(game.Alice, scorn)).Should().BeTrue();
        await game.ResolveAsync();

        hound.Zone.Should().Be(command ? ZoneType.Command : ZoneType.Hand);
        game.Bob.Zones.Hand.GetCards().Should().NotContain(tokens[0]);
        tokens.Select(t => t.Zone == ZoneType.Battlefield).Should().Equal(false, true);
    }

    // CR 707.10c: a copy has the targets of the spell, and each may be changed; the new ones are different objects too.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfRackAndRuinTakesTwoOthers(int seats)
    {
        using var game = Seats(seats);
        var four = Put(game, game.Bob, "Mind Stone", "Sol Ring");
        four.AddRange(Put(game, game.Players[^1], "Mind Stone", "Sol Ring"));
        var spare = Put(game, game.Bob, "Mind Stone")[0];
        var ruin = game.Place(game.Alice, "Rack and Ruin", ZoneType.Hand);
        var copier = game.Place(game.Alice, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{R}{R}{R}");
        Aim(game, four[0], four[1]);
        (await game.CastAsync(game.Alice, ruin)).Should().BeTrue();
        var original = game.Services.Stack.Top!;
        Aim(game, original);
        (await game.CastAsync(game.Alice, copier)).Should().BeTrue();
        // The new targets are asked for one by one; the second may not be the first.
        var asked = new List<TargetRequest>();
        game.Script(game.Alice).OtherTargets = request =>
        {
            asked.Add(request);
            return [four[1 + asked.Count]];
        };
        await game.ResolveAsync();

        asked.Should().HaveCount(2);
        asked[1].LegalCandidates.Should().Contain(four[3]).And.NotContain(four[2]);
        four.Should().OnlyContain(c => c.Zone == ZoneType.Graveyard);
        spare.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheElderUntapsExactlyTwo_AndTheMesaTapsExactlyTwo(int seats)
    {
        using var game = Seats(seats);
        var elder = Put(game, game.Alice, "Argothian Elder")[0];
        elder.HasSummoningSickness = false;
        var mine = Put(game, game.Alice, "Forest")[0];
        mine.Tap();
        var untap = elder.Abilities.OfType<ActivatedAbility>().Single();
        Aim(game, mine);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(untap, []))).Should().BeFalse("there is one land");
        elder.IsTapped.Should().BeFalse();
        var theirs = Put(game, game.Players[^1], "Island")[0];
        theirs.Tap();
        Aim(game, mine, theirs);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(untap, []))).Should().BeTrue();
        await game.ResolveAsync();
        (mine.IsTapped, theirs.IsTapped, elder.IsTapped).Should().Be((false, false, true));

        var mesa = (Permanent)game.Enter(game.Alice, "Wintermoon Mesa");
        mesa.IsTapped.Should().BeTrue("it enters tapped");
        mesa.Untap();
        game.AddMana(game.Alice, "{2}");
        var tap = mesa.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(tap, []))).Should().BeTrue();
        await game.ResolveAsync();
        (mine.IsTapped, theirs.IsTapped, mesa.Zone).Should().Be((true, true, ZoneType.Graveyard));
    }

    // The rest of the cards this slice made playable: each takes what it prints, of two owners, all at once, and no more.
    [Theory]
    [InlineData("Dust to Dust", "{1}{W}{W}", ZoneType.Exile, 2, 2, "Sol Ring", "Mind Stone")]
    [InlineData("Into the Core", "{2}{R}{R}", ZoneType.Exile, 2, 2, "Sol Ring", "Darksteel Myr")]
    [InlineData("Barrier Breach", "{2}{G}", ZoneType.Exile, 0, 3, "Glorious Anthem", "Bident of Thassa", "Glorious Anthem")]
    [InlineData("Sylvan Reclamation", "{3}{G}{W}", ZoneType.Exile, 0, 2, "Sol Ring", "Glorious Anthem")]
    [InlineData("Peace and Quiet", "{1}{W}", ZoneType.Graveyard, 2, 2, "Glorious Anthem", "Bident of Thassa")]
    [InlineData("Rain of Salt", "{4}{R}{R}", ZoneType.Graveyard, 2, 2, "Forest", "Island")]
    [InlineData("Early Frost", "{1}{U}", null, 0, 3, "Forest", "Island", "Swamp")]
    public async Task ASpellTakesTheTargetsItPrints(string name, string mana, ZoneType? to, int min, int max, params string[] targets)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            var picks = targets.Select((target, i) => Put(game, i == 0 ? game.Bob : game.Players[^1], target)[0]).ToArray();
            var others = Put(game, game.Bob, "Grizzly Bears", targets[0]);
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, mana);
            Aim(game, [.. picks]);
            (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
            await game.ResolveAsync();

            var asked = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;
            (asked.MinTargets, asked.MaxTargets).Should().Be((min, max));
            asked.LegalCandidates.Should().BeEquivalentTo([.. picks, others[1]]);
            picks.Should().OnlyContain(p => p.Zone == (to ?? ZoneType.Battlefield) && p.IsTapped == (to == null));
            others.Should().OnlyContain(p => p.Zone == ZoneType.Battlefield && !p.IsTapped);
            spell.Zone.Should().Be(ZoneType.Graveyard);
            game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        }
    }

    // Repulsor Bots: "other", so never itself; Intrusive Packbeast: opponents' only.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntryTriggersOfferWhatTheyPrint(int seats)
    {
        using var game = Seats(seats);
        var stone = Put(game, game.Alice, "Mind Stone")[0];
        var bears = Put(game, game.Bob, "Grizzly Bears")[0];
        var giant = Put(game, game.Players[^1], "Hill Giant")[0];
        var anthem = Put(game, game.Bob, "Glorious Anthem")[0];
        Aim(game, stone, bears);
        var bots = (Permanent)game.Enter(game.Alice, "Repulsor Bots");
        await game.ResolveAsync();
        game.Script(game.Alice).TargetRequestsSeen.Single().LegalCandidates.Should().BeEquivalentTo([stone, bears, giant]);
        (stone.Zone, bears.Zone, bots.Zone).Should().Be((ZoneType.Hand, ZoneType.Hand, ZoneType.Battlefield));

        Aim(game, giant);
        game.Enter(game.Alice, "Intrusive Packbeast");
        await game.ResolveAsync();
        var asked = game.Script(game.Alice).TargetRequestsSeen[^1];
        (asked.MinTargets, asked.MaxTargets).Should().Be((0, 2));
        asked.LegalCandidates.Should().BeEquivalentTo([giant]);
        (giant.IsTapped, bots.IsTapped).Should().Be((true, false));

        Aim(game, giant, bots);
        game.Enter(game.Alice, "Markov Warlord");
        await game.ResolveAsync();
        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should().HaveCount(4, "any creature, the Warlord too");
        new[] { giant, bots, anthem }.Select(c => game.Services.Effects.HasRestriction(c, CombatRestriction.CannotBlock))
            .Should().Equal(true, true, false);
    }

    // CR 102.3: a teammate is no opponent.
    [Fact]
    public async Task InATeamGameTheTeammatesCreaturesAreNotOffered()
    {
        using var game = new TestGame(bob: new(), carol: new(), dave: new(),
            seatTeams: System.Collections.Immutable.ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 1).Add(2, 0).Add(3, 1));
        game.SetTurn(game.Alice);
        var foes = Put(game, game.Bob, "Grizzly Bears");
        foes.AddRange(Put(game, game.Players[3], "Hill Giant"));
        var friend = Put(game, game.Carol, "Craw Wurm")[0];
        Aim(game, [.. foes]);
        game.Enter(game.Alice, "Intrusive Packbeast");
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Single().LegalCandidates.Should().BeEquivalentTo(foes);
        foes.Append(friend).Select(c => c.IsTapped).Should().Equal(true, true, false);
    }

    // A copy taken with the trigger of several targets still waiting asks for them in the copy, and the live game is as it was.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForkWithTheTriggerWaiting_ChoosesInTheFork(bool supplied)
    {
        using var game = Seats(3);
        var foes = Put(game, game.Bob, "Grizzly Bears", "Hill Giant", "Craw Wurm", "Hill Giant");
        game.Enter(game.Alice, "Armaggon, Future Shark");
        game.Services.Triggers.PendingCount.Should().Be(1);

        var agents = new Dictionary<Guid, ScriptedAgent>();
        var fork = SandboxGame.From(game.Players, new GameRandom(1), seat => agents[seat.Id] = new ScriptedAgent { PlainAnswers = true },
            supplied ? game.Services.Stack : null, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.OccurrenceIssues.Should().BeEmpty();
        agents[game.Alice.Id].OtherTargets = request =>
            [.. request.LegalCandidates.Where(c => foes.Take(3).Any(f => f.InstanceId == ((ICard)c).InstanceId))];
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        foes.Select(c => fork.State.CardMap[c.InstanceId].Zone).Should()
            .Equal(ZoneType.Graveyard, ZoneType.Graveyard, ZoneType.Graveyard, ZoneType.Battlefield);
        foes.Should().OnlyContain(c => c.Zone == ZoneType.Battlefield);
        game.Services.Triggers.PendingCount.Should().Be(1);
        Aim(game, foes[3]);
        await game.ResolveAsync();
        foes.Select(c => c.Zone).Should().Equal(ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Graveyard);
    }
}
