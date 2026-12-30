using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The rules beside the printed lines of bonuses that follow a chosen type or a creature's state: whose cards a
/// choice may look at, who still has to attack, and what changes while a spell waits.</summary>
[OwnCardRows("how each bot names a type and declares attackers beside these cards")]
public sealed class StaticStatusRulesInAGameTests
{
    private static TestGame New(int seats) => seats == 2 ? new() : new(carol: new(), dave: new());

    private static IPlayerAgent Bot(Player player, bool clientBot) =>
        clientBot ? BotSeat.Create(player, "Midrange", seed: 1) : new HeuristicBotAgent();

    // CR 614.12, 400.2 — a player knows the cards of their own deck, and neither its order nor anybody else's hidden cards.
    [Theory]
    [InlineData("Patchwork Banner", 2, false)]
    [InlineData("Patchwork Banner", 4, true)]
    [InlineData("Obelisk of Urd", 2, true)]
    [InlineData("Obelisk of Urd", 4, false)]
    [InlineData("Shared Triumph", 4, true)]
    [InlineData("Herald's Horn", 2, false)]
    public async Task ABotOnAnEmptyBoardNamesTheTypeOfItsOwnDeck(string card, int seats, bool clientBot)
    {
        using var game = New(seats);
        for (var i = 0; i < 3; i++)
        {
            game.Place(game.Alice, "Llanowar Elves", ZoneType.Library);
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        }
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        foreach (var other in game.Players.Skip(1))
        {
            game.Place(other, "Goblin Piker");
            for (var i = 0; i < 9; i++) game.Place(other, "Goblin Piker", i % 2 == 0 ? ZoneType.Hand : ZoneType.Library);
        }

        var before = CreatureTypes.Ranked(game.Alice, game.Players, againstOpponents: false);
        game.SetAgent(game.Alice, Bot(game.Alice, clientBot));
        var source = await game.EnterAsync(game.Alice, card);

        Assert.Equal("Bear", CreatureTypes.ChosenFor(source));
        Assert.Equal("Bear", before[0]);
        Assert.Equal(CreatureTypes.All.Order(), before.Order());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APersonSeesTheTypesOfTheirOwnDeckFirst(int seats)
    {
        using var game = New(seats);
        game.Place(game.Bob, "Goblin Piker");
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        string? first = null;
        game.Script(game.Alice).QueueChoice(options =>
        {
            first = options[0].ToString();
            return [options.Single(option => option.ToString() == "Goblin")];
        });
        var source = await game.EnterAsync(game.Alice, "Patchwork Banner");
        Assert.Equal("Bear", first);
        Assert.Equal("Goblin", CreatureTypes.ChosenFor(source));
    }

    // Engineered Plague reaches the chooser's creatures too, Plague Engineer only the opponents'.
    [Theory]
    [InlineData("Engineered Plague", false, "Elf")]
    [InlineData("Engineered Plague", true, "Elf")]
    [InlineData("Plague Engineer", false, "Goblin")]
    [InlineData("Plague Engineer", true, "Goblin")]
    public async Task ATypeThatIsHurtIsJudgedByBothSidesOfTheBoardAndNoHiddenCard(string card, bool clientBot, string named)
    {
        using var game = New(4);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, new Creature("Own Goblin", "", 1, 1, subtypes: [CardSubtype.Goblin]));
        game.Place(game.Bob, new Creature("Goblin", "", 1, 1, subtypes: [CardSubtype.Goblin]));
        game.Place(game.Carol, new Creature("Goblin", "", 1, 1, subtypes: [CardSubtype.Goblin]));
        game.Place(game.Players[3], new Creature("Elf", "", 1, 1, subtypes: [CardSubtype.Elf]));
        for (var i = 0; i < 5; i++)
        {
            game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
            game.Place(game.Bob, "Grizzly Bears", ZoneType.Library);
        }

        game.SetAgent(game.Alice, Bot(game.Alice, clientBot));
        var source = await game.EnterAsync(game.Alice, card);
        Assert.Equal(named, CreatureTypes.ChosenFor(source));
    }

    // CR 508.1d — a creature that attacks each combat if able is declared, though the tap kills it.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ACreatureThatHasToAttackIsDeclaredThoughTappingKillsIt(int seats, bool clientBot)
    {
        using var game = New(seats);
        var castle = (Permanent)game.Place(game.Alice, "Castle");
        var forced = (Permanent)game.Place(game.Alice, "Juggernaut");
        var free = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();
        foreach (var creature in new[] { forced, free })
        {
            creature.ClearSummoningSickness();
            DamageFunnel.Deal(creature, 3, castle, events: game.Services.EventBus);
        }
        Assert.Equal(5, forced.GetEffectiveToughness());
        var request = new AttackRequest(game.Alice, [forced, free], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var context = game.Context(game.Alice).Declaring(request);

        var plan = await Bot(game.Alice, clientBot).DeclareAttackersAsync(context, request.Eligible);

        Assert.Null(request.Check(plan));
        Assert.Same(forced, Assert.Single(plan.Attackers).Attacker);
    }

    // CR 508.1f, 702.20b, 702.12b — vigilance keeps the bonus, and lethal damage doesn't destroy an indestructible creature.
    [Theory]
    [InlineData("Vigilance", false)]
    [InlineData("Vigilance", true)]
    [InlineData("Indestructible", false)]
    [InlineData("Indestructible", true)]
    public async Task ACreatureThatOutlivesItsAttackIsNotHeldBack(string keyword, bool clientBot)
    {
        using var game = New(2);
        var castle = (Permanent)game.Place(game.Alice, "Castle");
        var creature = game.Place(game.Alice, new Creature("Fixture Attacker", "", 3, 2));
        creature.AddAbility(new Abilities.KeywordAbility(keyword));
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();
        creature.ClearSummoningSickness();
        DamageFunnel.Deal(creature, 2, castle, events: game.Services.EventBus);
        var request = new AttackRequest(game.Alice, [creature], game.Players, game.Services.Effects, game.Services.AttackRestrictions);

        var plan = await Bot(game.Alice, clientBot).DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible);

        Assert.Single(plan.Attackers);
    }

    // CR 700.9 — another filter that reads what is attached or put on a creature costs the forecast no passes of its own.
    [Fact]
    public void AModifiedGroupBesideAnUntappedOneSharesThePassesOfTheForecast()
    {
        using var game = New(2);
        var castle = (Permanent)game.Place(game.Alice, "Castle");
        game.Place(game.Alice, "Temperamental Oozewagg");
        var attackers = Enumerable.Range(0, 100).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        using var scope = game.Game.EnterScope();
        DamageFunnel.Deal(attackers[0], 2, castle, events: game.Services.EventBus);
        attackers[1].Counters.Add(CounterType.PlusOnePlusOne, 1);
        var forecast = StaticCombatPolicy.For(game.Alice, forecastAttack: true)!;
        foreach (var attacker in attackers) Assert.Equal(-2, forecast.After([attacker]).SizeDelta(attacker).Toughness);
        Assert.InRange(forecast.Passes, 1, 2);
        Assert.Equal(attackers.Skip(1), StaticCombatPolicy.SurvivingAttacks(game.Alice, attackers));
    }

    [Fact]
    public void ABoardWithoutSuchABonusPaysNothingPerCreatureForTheForecast()
    {
        using var game = New(2);
        var attackers = Enumerable.Range(0, 100).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        using var scope = game.Game.EnterScope();
        IReadOnlyList<Permanent>? kept = null;
        // One small object, whatever the size of the board.
        AllocationMeasurement.MeasureBytes(() => kept = StaticCombatPolicy.SurvivingAttacks(game.Alice, attackers)).AtMost(64);
        Assert.Same(attackers, kept);
    }

    // CR 700.9, 702.26b, 704.5n — the count of modified creatures and the group in the layers give one answer.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothReadingsOfModifiedAgreeWhileCountersAndAttachmentsChange(int seats)
    {
        using var game = New(seats);
        game.Place(game.Alice, "Invigorating Hot Spring");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        using var scope = game.Game.EnterScope();
        Same(false);

        var aura = (Permanent)game.Place(game.Bob, "Pacifism");
        aura.AttachTo(bear);
        Same(false);
        var theft = ControlEffects.Gain(aura, game.Alice);
        game.Services.Effects.Register(theft);
        Same(true);
        aura.SetPhasedStatus(new(game.Alice.Id));
        Same(false);
        aura.SetPhasedStatus(null);
        Same(true);
        game.Services.Effects.Unregister(theft);
        Same(false);
        // The recipient changes sides instead: now the Aura's controller controls it, and the Hot Spring's doesn't.
        var bearStolen = ControlEffects.Gain(bear, game.Bob);
        game.Services.Effects.Register(bearStolen);
        Assert.True(CurrentCharacteristics.IsModified(bear));
        Assert.False(bear.HasEffectiveKeyword("Haste"));
        game.Services.Effects.Unregister(bearStolen);
        Same(false);

        var equipment = (Permanent)game.Place(game.Bob, "Bonesplitter");
        equipment.AttachTo(bear);
        Same(true);
        var animation = TypeEffects.AddType(equipment, CardType.Creature);
        game.Services.Effects.Register(animation);
        game.CheckStateBasedActions();
        Assert.Null(equipment.AttachedTo);
        Same(false);

        foreach (var kind in new[] { CounterType.Charge, CounterType.MinusOneMinusOne, CounterType.PlusOnePlusOne })
        {
            bear.Counters.Add(kind, 1);
            Same(true);
            bear.Counters.Remove(kind, 1);
            Same(false);
        }
        await game.ResolveAsync();

        void Same(bool modified)
        {
            Assert.Equal(modified, CurrentCharacteristics.IsModified(bear));
            Assert.Equal(modified, bear.HasEffectiveKeyword("Haste"));
        }
    }

    // CR 510.4, 611.3a — trample that comes from the last counter is gone when the counter is, before damage.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LosingTheLastCounterAfterBlocksTakesTrampleAway(int seats)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains"]);
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        game.Place(game.Alice, "Temperamental Oozewagg");
        var attacker = game.Place(game.Alice, new Creature("Fixture Attacker", "", 5, 5));
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        using (game.Game.EnterScope()) attacker.Counters.Add(CounterType.Charge, 1);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.True(attacker.HasEffectiveKeyword("Trample"));
            attacker.Counters.Remove(CounterType.Charge, 1);
            Assert.False(attacker.HasEffectiveKeyword("Trample"));
            return PriorityAction.Pass;
        });
        var combat = await KeywordLines.Fight(game, game.Alice, [attacker], (blocker, attacker));
        Assert.True(combat.Blocked(blocker, attacker));
        Assert.Equal(0, combat.DealtBy(attacker, game.Bob));
    }

    // CR 903.3, 903.3d, 400.7, 708.2 — the designation is the card's.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TwoCommandersFaceDownOrBackAgainAreStillCommanders(int seats)
    {
        using var game = New(seats);
        var protector = (Permanent)game.Place(game.Alice, "Bastion Protector");
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        var vehicle = (Permanent)game.Place(game.Alice, "Weatherlight");
        foreach (var commander in new[] { first, second, vehicle }) game.Game.Commanders.Designate(commander, game.Alice, null);
        using var scope = game.Game.EnterScope();
        Assert.Equal((4, 5), (first.GetEffectiveToughness(), second.GetEffectiveToughness()));
        Assert.False(protector.HasEffectiveKeyword("Indestructible"));
        // "Commander creatures" leaves out a commander that isn't a creature, until it is one.
        Assert.False(vehicle.HasEffectiveKeyword("Indestructible"));
        game.Services.Effects.Register(TypeEffects.AddType(vehicle, CardType.Creature));
        Assert.True(vehicle.HasEffectiveKeyword("Indestructible"));

        second.MarkFaceDown();
        Assert.True(second.HasEffectiveKeyword("Indestructible"));
        game.Leave(first, ZoneType.Exile);
        game.MoveOntoBattlefield(game.Alice, first);
        Assert.Equal(4, first.GetEffectiveToughness());
    }

    // CR 611.3a, 508.1f — "untapped" and "not attacking" are two questions.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AVigilantAttackerKeepsCastlesBonusAndLosesArcadess(int seats)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains"]);
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        game.Place(game.Alice, "Castle");
        var dragon = (Permanent)game.Place(game.Alice, "Arcades Sabboth");
        var attacker = game.Place(game.Alice, new Creature("Fixture Guard", "", 1, 1));
        attacker.AddAbility(new Abilities.KeywordAbility("Vigilance"));
        attacker.ClearSummoningSickness();
        Assert.Equal((5, 11), (attacker.GetEffectiveToughness(), dragon.GetEffectiveToughness()));
        (bool Tapped, int Toughness)? during = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            during = (attacker.IsTapped, attacker.GetEffectiveToughness());
            return PriorityAction.Pass;
        });
        game.SetTurn(game.Alice);
        await KeywordLines.FightInCurrentTurn(game, game.Alice, [attacker]);
        Assert.Equal((false, 3), during);
        Assert.Equal(5, attacker.GetEffectiveToughness());
    }

    // CR 608.2b, 702.11b — the target is judged again as the spell resolves.
    [Theory]
    [InlineData("Oak Street Innkeeper", false, true)]
    [InlineData("Oak Street Innkeeper", false, false)]
    [InlineData("Saryth, the Viper's Fang", true, true)]
    [InlineData("Saryth, the Viper's Fang", true, false)]
    public async Task HexproofThatComesOrGoesWithTheTapDecidesAsTheRemovalResolves(string card, bool tapped, bool keepsHexproof)
    {
        using var game = New(4);
        game.Place(game.Alice, card);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Bob);
        using var scope = game.Game.EnterScope();
        if (tapped) bear.Tap();
        Assert.False(bear.HasEffectiveKeyword("Hexproof"));
        var murder = game.Place(game.Bob, "Murder", ZoneType.Hand);
        game.AddMana(game.Bob, "1BB");
        Assert.True(await game.CastAsync(game.Bob, murder, bear));

        Turn();
        Assert.True(bear.HasEffectiveKeyword("Hexproof"));
        if (!keepsHexproof)
        {
            Turn();
            Assert.False(bear.HasEffectiveKeyword("Hexproof"));
        }
        await game.ResolveAsync();
        Assert.Equal(keepsHexproof ? ZoneType.Battlefield : ZoneType.Graveyard, bear.Zone);

        void Turn()
        {
            if (bear.IsTapped) bear.Untap();
            else bear.Tap();
        }
    }

    // CR 607.2d — each ability reads the type its own permanent named, whichever permanent named one last.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoSourcesEachReadTheTypeTheyNamedThemselves(bool bearFirst)
    {
        using var game = New(2);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var triumph = Naming(game.Alice, "Shared Triumph", bearFirst ? "Bear" : "Elf");
        var banner = Naming(game.Alice, "Patchwork Banner", bearFirst ? "Elf" : "Bear");
        var resolve = Naming(game.Bob, "Steely Resolve", "Elf");
        Assert.Equal((3, 3), (bear.GetEffectiveToughness(), bear.GetEffectivePower()));
        Assert.Equal((2, 2), (elf.GetEffectiveToughness(), elf.GetEffectivePower()));
        Assert.Equal((false, true), (bear.HasEffectiveKeyword("Shroud"), elf.HasEffectiveKeyword("Shroud")));

        game.Leave(banner, ZoneType.Graveyard);
        Assert.Equal(bearFirst ? (3, 1) : (2, 2), (bear.GetEffectivePower(), elf.GetEffectivePower()));
        game.Leave(triumph, ZoneType.Graveyard);
        Assert.Equal((2, 1), (bear.GetEffectivePower(), elf.GetEffectivePower()));
        Assert.True(elf.HasEffectiveKeyword("Shroud"));
        game.Leave(resolve, ZoneType.Graveyard);
        Assert.False(elf.HasEffectiveKeyword("Shroud"));

        Permanent Naming(Player player, string card, string type)
        {
            game.Script(player).QueueChoice(options => [options.Single(option => option.ToString() == type)]);
            return (Permanent)game.Enter(player, card);
        }
    }

    // CR 115.10a, 602.2b — "another target": the untapping costs Saryth its own tap, and it can't be the target.
    [Fact]
    public async Task SarythUntapsAnotherCreatureAndNeverItself()
    {
        using var game = New(2);
        var saryth = (Permanent)game.Place(game.Alice, "Saryth, the Viper's Fang");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        using var scope = game.Game.EnterScope();
        saryth.ClearSummoningSickness();
        bear.Tap();
        var untap = saryth.Abilities.OfType<IActivatedAbility>().Single();
        game.AddMana(game.Alice, "1");
        var offered = await KeywordLines.TargetsOffered(game, () => game.ActivateAsync(game.Alice, untap, bear));
        Assert.Contains(bear, offered);
        Assert.DoesNotContain(saryth, offered);
        await game.ResolveAsync();
        Assert.False(bear.IsTapped);
        Assert.True(saryth.IsTapped);
        Assert.False(saryth.HasEffectiveKeyword("Deathtouch"));
    }

    // CR 113.2c, 613.6, 613.8, 702.131b — the size and the vigilance are one ability: both go and come back together.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void RadiantDestinyLosesBothHalvesWithItsAbilityAndReadsTheNewControllersBlessing(int seats)
    {
        using var game = New(seats);
        var ours = game.Place(game.Alice, new Creature("Our Goblin", "", 2, 2, subtypes: [CardSubtype.Goblin]));
        var theirs = game.Place(game.Bob, new Creature("Their Goblin", "", 2, 2, subtypes: [CardSubtype.Goblin]));
        StaticBonusGroupWorld.Choose(game, game.Alice);
        var source = (Permanent)game.Enter(game.Alice, "Radiant Destiny");
        using var scope = game.Game.EnterScope();
        game.Place(game.Bob, "Tendershoot Dryad");
        TenPermanents(game.Bob);
        Assert.True(game.Bob.HasCitysBlessing);
        Assert.Equal((3, false), Of(ours));
        TenPermanents(game.Alice);
        Assert.True(game.Alice.HasCitysBlessing);
        Assert.Equal((3, true), Of(ours));

        var blank = AbilityEffects.LoseAll(source);
        game.Services.Effects.Register(blank);
        Assert.Equal((2, false), Of(ours));
        game.Services.Effects.Unregister(blank);
        Assert.Equal((3, true), Of(ours));

        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        Assert.Equal((2, false), Of(ours));
        Assert.Equal((3, true), Of(theirs));
        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal((2, false), Of(theirs));

        void TenPermanents(Player player)
        {
            for (var i = 0; i < 10; i++) game.Enter(player, "Forest");
            game.CheckStateBasedActions();
        }

        static (int, bool) Of(Permanent creature) => (creature.GetEffectiveToughness(), creature.HasEffectiveKeyword("Vigilance"));
    }

    // CR 113.6b, 509.1b, 702.14c — Filth asks the defender's lands for the block and its owner's for the grant.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void FilthHelpsOnlyAgainstADefenderWithASwampAndTwoCopiesAreNoMore(int seats)
    {
        using var game = New(seats);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var swamp = game.Place(game.Alice, "Swamp");
        var first = game.Place(game.Alice, "Filth", ZoneType.Graveyard);
        var second = game.Place(game.Alice, "Filth", ZoneType.Graveyard);
        using var scope = game.Game.EnterScope();
        Assert.True(attacker.HasEffectiveKeyword("Swampwalk"));
        Assert.True(ColorEvasionProof.CheckOffer(game, game.Bob, attacker, blocker));
        var theirs = game.Place(game.Bob, "Swamp");
        Assert.False(ColorEvasionProof.CheckOffer(game, game.Bob, attacker, blocker));
        game.Services.Zones.MoveCard(first, ZoneType.Graveyard, ZoneType.Exile);
        Assert.False(ColorEvasionProof.CheckOffer(game, game.Bob, attacker, blocker));
        game.Services.Zones.MoveCard(second, ZoneType.Graveyard, ZoneType.Exile);
        Assert.True(ColorEvasionProof.CheckOffer(game, game.Bob, attacker, blocker));
        Assert.Equal(game.Bob, theirs.Controller);
        Assert.Equal(game.Alice, swamp.Controller);
    }

    // CR 509.1b, 509.1h — Wonder exiled before blocks lets the ground creature block.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WonderExiledInAnswerToTheAttackLetsAGroundCreatureBlock(int seats)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains"]);
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.Place(game.Alice, "Island");
        var wonder = game.Place(game.Alice, "Wonder", ZoneType.Graveyard);
        attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.True(attacker.HasEffectiveKeyword("Flying"));
            game.Services.Zones.MoveCard(wonder, ZoneType.Graveyard, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        var combat = await KeywordLines.Fight(game, game.Alice, [attacker], (blocker, attacker));
        Assert.True(combat.Blocked(blocker, attacker));
        Assert.Equal(0, combat.DealtBy(attacker, game.Bob));
        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
    }

    // CR 400.7, 607.2d — each arrival is a new object and asks again.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABlinkedBannerForgetsItsTypeAndAsksAgain(int seats)
    {
        using var game = New(seats);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        Answer("Bear");
        var banner = await game.EnterAsync(game.Alice, "Patchwork Banner");
        Assert.Equal((3, 1), (bear.GetEffectiveToughness(), elf.GetEffectiveToughness()));
        game.Leave(banner, ZoneType.Exile);
        Assert.Null(CreatureTypes.ChosenFor(banner));
        Assert.Equal((2, 1), (bear.GetEffectiveToughness(), elf.GetEffectiveToughness()));
        Answer("Elf");
        game.MoveOntoBattlefield(game.Alice, banner);
        Assert.Equal("Elf", CreatureTypes.ChosenFor(banner));
        Assert.Equal((2, 2), (bear.GetEffectiveToughness(), elf.GetEffectiveToughness()));

        void Answer(string type) =>
            game.Script(game.Alice).QueueChoice(options => [options.Single(option => option.ToString() == type)]);
    }
}
