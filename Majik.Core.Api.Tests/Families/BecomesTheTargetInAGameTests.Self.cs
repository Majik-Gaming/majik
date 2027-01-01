using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

// CR 603.2, 603.2c, 603.3b, 608.2h, 113.7a: "whenever this creature becomes the target of ..." and the watched Sliver form,
// each printed line of each card in a real game.
public sealed partial class BecomesTheTargetInAGameTests
{
    private static int Life(Player player) => player.LifeTotal;

    private static bool CanBlock(TestGame game, Permanent blocker, Permanent attacker) =>
        BlockLegality.CanBlock((Creature)blocker, (Creature)attacker, game.Services.Effects);

    private static async Task CastAndResolve(TestGame game, Player caster, string spell, params object[] targets)
    {
        await Cast(game, caster, spell, targets);
        await game.ResolveAsync();
    }

    private static async Task ActivateAndResolve(TestGame game, Player player, Permanent source, params object[] targets)
    {
        await Activate(game, player, source, targets);
        await game.ResolveAsync();
    }

    // Segmented Wurm, Angelic Protector, Task Force, Tethered Skirge, Cephalid Aristocrat: any spell or ability, anyone's.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATargetedProtectorAndTaskForceToughenBeforeTheSpellResolves(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var angel = Put(game, you, "Angelic Protector");
        var force = Put(game, you, "Task Force");
        var ground = Put(game, them, "Grizzly Bears");
        var spider = Put(game, them, "Giant Spider");
        var icy = Put(game, them, "Icy Manipulator");
        game.SetTurn(you);

        Assert.False(CanBlock(game, ground, angel));
        Assert.True(CanBlock(game, spider, angel));

        // CR 603.3b: the ability resolves first, so three damage leaves each alive.
        await CastAndResolve(game, them, "Lightning Bolt", angel);
        Assert.True(angel.IsPresentOnBattlefield);
        Assert.Equal(5, Toughness(angel));
        await CastAndResolve(game, them, "Lightning Bolt", force);
        Assert.True(force.IsPresentOnBattlefield);
        Assert.Equal(6, Toughness(force));

        await ActivateAndResolve(game, them, icy, angel);
        Assert.Equal(8, Toughness(angel));
        Assert.Equal(6, Toughness(force));

        await CastAndResolve(game, you, "Giant Growth", force);
        Assert.Equal(12, Toughness(force));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATargetedWurmShrinksAndASkirgeCostsItsControllerLife(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var wurm = Put(game, you, "Segmented Wurm");
        var skirge = Put(game, you, "Tethered Skirge");
        var ground = Put(game, them, "Grizzly Bears");
        var icy = Put(game, them, "Icy Manipulator");
        var mine = Put(game, you, "Icy Manipulator");
        game.SetTurn(you);

        Assert.False(CanBlock(game, ground, skirge));

        await CastAndResolve(game, you, "Giant Growth", wurm);
        Assert.Equal(1, wurm.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(7, Power(wurm));
        await ActivateAndResolve(game, them, icy, wurm);
        Assert.Equal(2, wurm.Counters.Count(CounterType.MinusOneMinusOne));

        var before = Life(you);
        var theirs = Life(them);
        await CastAndResolve(game, them, "Giant Growth", skirge);
        Assert.Equal(before - 1, Life(you));
        await ActivateAndResolve(game, you, mine, skirge);
        Assert.Equal(before - 2, Life(you));
        Assert.Equal(theirs, Life(them));

        // CR 603.3a: a stolen Skirge's ability is its new controller's.
        skirge.ChangeController(them);
        await CastAndResolve(game, you, "Giant Growth", skirge);
        Assert.Equal(before - 2, Life(you));
        Assert.Equal(theirs - 1, Life(them));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATargetedAristocratMillsItsControllersTwoCards(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var aristocrat = Put(game, you, "Cephalid Aristocrat");
        Stock(game, you);
        Stock(game, them);
        game.SetTurn(you);

        await CastAndResolve(game, them, "Giant Growth", aristocrat);

        Assert.Equal(4, you.Zones.Library.GetCards().Count());
        Assert.Equal(6, them.Zones.Library.GetCards().Count());
    }

    // ---- "an opponent controls": the Liege, Mossdog, Old Fat Spider, Ruric Thar, Thorn Lieutenant.

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLiegeTakesFourLifeFromTheOpponentWhoAimsAtIt(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var liege = Put(game, you, "Ashenmoor Liege");
        var black = Put(game, you, "Walking Corpse");
        var red = Put(game, you, "Goblin Piker");
        var both = Put(game, you, "Rakdos Cackler");
        var green = Put(game, you, "Grizzly Bears");
        var theirs = Put(game, them, "Walking Corpse");
        game.SetTurn(you);

        Assert.Equal(4, Power(liege));
        Assert.Equal(1, Toughness(liege));
        Assert.Equal(3, Power(black));
        Assert.Equal(3, Power(red));
        Assert.Equal(3, Power(both));
        Assert.Equal(2, Power(green));
        Assert.Equal(2, Power(theirs));

        var mine = Life(you);
        var others = game.Players.Where(p => p != them).Select(Life).ToArray();
        await CastAndResolve(game, you, "Giant Growth", liege);
        Assert.Equal(mine, Life(you));

        var before = Life(them);
        await CastAndResolve(game, them, "Giant Growth", liege);
        Assert.Equal(before - 4, Life(them));
        Assert.Equal(others, game.Players.Where(p => p != them).Select(Life).ToArray());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MossdogSpiderAndRuricAnswerOnlyAnOpponent(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var dog = Put(game, you, "Mossdog");
        var spider = Put(game, you, "Old Fat Spider");
        var ruric = Put(game, you, "Ruric Thar, Biomagus");
        var small = Put(game, them, "Grizzly Bears");
        var big = Put(game, them, "Craw Wurm");
        var icy = Put(game, them, "Icy Manipulator");
        Stock(game, you);
        game.SetTurn(you);

        Assert.False(CanBlock(game, small, spider));
        Assert.True(CanBlock(game, big, spider));
        var flier = Put(game, them, "Wind Drake");
        Assert.True(CanBlock(game, spider, flier));
        Assert.False(CanBlock(game, big, ruric));

        // CR 702.108b: each prowess triggers for itself, and your own spell draws nothing.
        var held = Hand(you);
        await CastAndResolve(game, you, "Giant Growth", ruric);
        Assert.Equal(4 + 3 + 2, Power(ruric));
        Assert.Equal(held, Hand(you));
        await CastAndResolve(game, you, "Giant Growth", dog);
        await CastAndResolve(game, you, "Giant Growth", spider);
        Assert.Equal(0, Counters(dog));
        Assert.Equal(held, Hand(you));

        await CastAndResolve(game, them, "Giant Growth", dog);
        Assert.Equal(1, Counters(dog));
        await ActivateAndResolve(game, them, icy, spider);
        Assert.Equal(held + 1, Hand(you));
        await CastAndResolve(game, them, "Giant Growth", ruric);
        Assert.Equal(held + 2, Hand(you));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThornLieutenantLeavesAnElfForAnOpponentAndPumps(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var elf = Put(game, you, "Thorn Lieutenant");
        game.SetTurn(you);

        await CastAndResolve(game, you, "Giant Growth", elf);
        Assert.Empty(Tokens(game, you));
        await CastAndResolve(game, them, "Giant Growth", elf);
        var token = Assert.Single(Tokens(game, you));
        Assert.Equal(1, Power(token));
        Assert.Equal(1, Toughness(token));
        Assert.Empty(Tokens(game, them));

        var power = Power(elf);
        await ActivateAndResolve(game, you, elf);
        Assert.Equal(power + 4, Power(elf));
    }

    // ---- "a spell you control", an Aura spell: Stormchaser Drake, Illuminator Virtuoso, Fugitive Druid.

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyYourSpellDrawsForTheDrakeAndMakesTheVirtuosoConnive(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var drake = Put(game, you, "Stormchaser Drake");
        var virtuoso = Put(game, you, "Illuminator Virtuoso");
        var ground = Put(game, them, "Grizzly Bears");
        var icy = Put(game, you, "Icy Manipulator");
        for (var i = 0; i < 6; i++) game.Place(you, "Grizzly Bears", ZoneType.Library);
        game.SetTurn(you);

        Assert.False(CanBlock(game, ground, drake));
        Assert.True(virtuoso.Abilities.Count > 0);

        await CastAndResolve(game, them, "Giant Growth", drake);
        await CastAndResolve(game, them, "Giant Growth", virtuoso);
        await ActivateAndResolve(game, you, icy, drake);
        Assert.Equal(0, Hand(you));
        Assert.Equal(0, Counters(virtuoso));

        await CastAndResolve(game, you, "Giant Growth", drake);
        Assert.Equal(1, Hand(you));
        var held = you.Zones.Hand.GetCards().Single();
        game.Services.Zones.MoveCard(held, ZoneType.Hand, ZoneType.Library);

        // CR 701.50a: it draws, discards the nonland card it has and gets a counter.
        await CastAndResolve(game, you, "Giant Growth", virtuoso);
        Assert.Equal(0, Hand(you));
        Assert.Equal(1, Counters(virtuoso));
    }

    // CR 702.4b: double strike deals damage in both combat damage steps.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheVirtuosoStrikesTwice(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var virtuoso = Put(game, you, "Illuminator Virtuoso");
        virtuoso.ClearSummoningSickness();
        game.SetTurn(you);
        var before = Life(them);
        Stock(game, you);
        Stock(game, them);

        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(virtuoso, them)]));
        await game.RunTurnAsync(you);

        Assert.Equal(before - 2, Life(them));
    }

    // CR 702.10b: haste attacks the turn it came.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LavaRunnerAttacksAtOnceAndTakesALandFromWhoeverAims(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var forest = Put(game, them, "Forest");
        var island = Put(game, them, "Island");
        var own = Put(game, you, "Mountain");
        game.SetTurn(you);
        await CastAndResolve(game, you, "Lava Runner");
        var runner = you.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == "Lava Runner");
        Assert.True(BlockLegality.CanAttack((Creature)runner, out _));

        game.Script(them).QueueChoice(offered => [island]);
        await CastAndResolve(game, them, "Giant Growth", runner);
        Assert.Equal(ZoneType.Graveyard, island.Zone);
        Assert.True(forest.IsPresentOnBattlefield);
        Assert.True(own.IsPresentOnBattlefield);

        await CastAndResolve(game, you, "Giant Growth", runner);
        Assert.Equal(ZoneType.Graveyard, own.Zone);
        Assert.True(forest.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RetromancerDealsThreeToWhoeverAimsEvenAfterItLeft(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var retromancer = Put(game, you, "Retromancer");
        var icy = Put(game, them, "Icy Manipulator");
        game.SetTurn(you);

        var mine = Life(you);
        var theirs = Life(them);
        await ActivateAndResolve(game, them, icy, retromancer);
        Assert.Equal(theirs - 3, Life(them));
        await CastAndResolve(game, you, "Giant Growth", retromancer);
        Assert.Equal(mine - 3, Life(you));

        // CR 113.7a: it left in response and still deals the damage.
        await Cast(game, them, "Giant Growth", retromancer);
        game.Services.Zones.MoveCard(retromancer, ZoneType.Battlefield, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(theirs - 6, Life(them));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FugitiveDruidDrawsForAnAuraSpellAlone(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var druid = Put(game, you, "Fugitive Druid");
        var icy = Put(game, them, "Icy Manipulator");
        Stock(game, you);
        game.SetTurn(you);

        await CastAndResolve(game, them, "Giant Growth", druid);
        await ActivateAndResolve(game, them, icy, druid);
        Assert.Equal(0, Hand(you));

        await CastAndResolve(game, you, "Holy Strength", druid);
        Assert.Equal(1, Hand(you));
        game.SetTurn(them, turn: 2);
        await CastAndResolve(game, them, "Holy Strength", druid);
        Assert.Equal(2, Hand(you));
    }

    // ---- "counter that spell or ability": the Glasskites and Glyph Keeper, first time each turn.

    [Theory]
    [InlineData(2, "Jetting Glasskite")]
    [InlineData(4, "Jetting Glasskite")]
    [InlineData(2, "Shimmering Glasskite")]
    [InlineData(4, "Shimmering Glasskite")]
    [InlineData(2, "Glyph Keeper")]
    [InlineData(4, "Glyph Keeper")]
    public async Task TheFirstThingThatAimsEachTurnIsCountered(int seats, string name)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var flier = Put(game, you, name);
        var ground = Put(game, them, "Grizzly Bears");
        var icy = Put(game, them, "Icy Manipulator");
        game.SetTurn(you);
        Assert.False(CanBlock(game, ground, flier));

        var bolt = await Cast(game, them, "Lightning Bolt", flier);
        await game.ResolveAsync();
        Assert.True(flier.IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
        Assert.Equal(0, flier.MarkedDamage);

        // CR 603.2: the second time this turn goes through.
        await CastAndResolve(game, them, "Giant Growth", flier);
        Assert.Equal(Printed(name) + 3, Power(flier));

        game.SetTurn(them, turn: 2);
        await ActivateAndResolve(game, them, icy, flier);
        Assert.False(flier.IsTapped);
    }

    private static int Printed(string name) => name switch { "Jetting Glasskite" => 4, "Shimmering Glasskite" => 2, _ => 5 };

    // CR 702.128a: the embalmed token copy has the ability too.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnEmbalmedGlyphKeeperStillCounters(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var card = game.Place(you, "Glyph Keeper", ZoneType.Graveyard);
        game.SetTurn(you);
        game.AddMana(you, "UUUUUUU");
        Assert.True(await game.ActivateAsync(you, ZoneKeywords.AbilityOf(card, "Embalm")!));
        await game.ResolveAsync();
        var token = Assert.Single(Tokens(game, you));

        var bolt = await Cast(game, them, "Lightning Bolt", token);
        await game.ResolveAsync();
        Assert.True(token.IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
    }

    // ---- Diffusion Sliver: "counter that spell or ability unless its controller pays {2}".

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DiffusionSliverAsksTheOpponentWhoAimsAtASliverToPay(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var diffusion = Put(game, you, "Diffusion Sliver");
        var muscle = Put(game, you, "Muscle Sliver");
        var bears = Put(game, you, "Grizzly Bears");
        var icy = Put(game, them, "Icy Manipulator");
        game.SetTurn(you);

        // CR 118.12a: they have the mana left over and pay, so the spell resolves.
        game.Script(them).QueueYesNo(true);
        await CastAndResolve(game, them, "Giant Growth", muscle);
        Assert.Equal(5, Power(muscle));

        // They decline: the spell is countered.
        game.Script(them).QueueYesNo(false);
        var bolt = await Cast(game, them, "Lightning Bolt", diffusion);
        await game.ResolveAsync();
        Assert.True(diffusion.IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Graveyard, bolt.Zone);

        // An ability is countered too.
        game.Script(them).QueueYesNo(false);
        await ActivateAndResolve(game, them, icy, diffusion);
        Assert.False(diffusion.IsTapped);

        // Neither your own spell nor a creature that is no Sliver asks anything.
        await CastAndResolve(game, you, "Giant Growth", diffusion);
        Assert.Equal(5, Power(diffusion));
        await CastAndResolve(game, them, "Giant Growth", bears);
        Assert.Equal(5, Power(bears));
    }

    // ---- Whiskerquill Scribe, valiant (CR 207.2c): your first each turn.

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheScribeLootsForYourFirstEachTurnAlone(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var scribe = Put(game, you, "Whiskerquill Scribe");
        var spare = game.Place(you, "Plains", ZoneType.Hand);
        Stock(game, you);
        game.SetTurn(you);

        await CastAndResolve(game, them, "Giant Growth", scribe);
        Assert.Equal(6, you.Zones.Library.GetCards().Count());

        game.Script(you).QueueYesNo(true);
        await CastAndResolve(game, you, "Giant Growth", scribe);
        Assert.Equal(5, you.Zones.Library.GetCards().Count());
        Assert.Equal(ZoneType.Graveyard, spare.Zone);
        Assert.Equal(1, Hand(you));

        await CastAndResolve(game, you, "Giant Growth", scribe);
        Assert.Equal(5, you.Zones.Library.GetCards().Count());
    }

    // ---- Livewire Lash gives its creature the words: a spell of anyone's, and no ability (CR 113.3c, 603.2).

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCreatureWearingTheLashShootsBackAtEverySpellButNoAbility(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var lash = Put(game, you, "Livewire Lash");
        var bearer = Put(game, you, "Grizzly Bears");
        var bare = Put(game, you, "Craw Wurm");
        var theirs = Put(game, them, "Grizzly Bears");
        var icy = Put(game, them, "Icy Manipulator");
        game.SetTurn(you);
        await ActivateAndResolve(game, you, lash, bearer);
        Assert.Equal(4, Power(bearer));
        Assert.Equal(2, Toughness(bearer));

        await ActivateAndResolve(game, them, icy, bearer);
        await CastAndResolve(game, them, "Giant Growth", bare);
        Assert.Equal(20, Life(them));

        game.Script(you).QueueTargets([them]);
        await CastAndResolve(game, them, "Giant Growth", bearer);
        Assert.Equal(18, Life(them));

        // Your own spell too.
        var growth = game.Place(you, "Giant Growth", ZoneType.Hand);
        game.AddMana(you, "G");
        game.Script(you).QueueTargets([bearer]);
        game.Script(you).QueueTargets([them]);
        await Send(game, you, growth);
        await game.ResolveAsync();
        Assert.Equal(16, Life(them));
        Assert.Equal(10, Power(bearer));

        // CR 603.3b: the damage is dealt before the spell resolves, so it happens though the spell then kills the creature.
        game.Script(you).QueueTargets([theirs]);
        await CastAndResolve(game, them, "Terror", bearer);
        Assert.False(theirs.IsPresentOnBattlefield);
        Assert.False(bearer.IsPresentOnBattlefield);
    }

    // ---- Frost Titan: taps as it enters and attacks, and charges an opponent {2} to aim at it (CR 118.12a, 502.3).

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FrostTitanHoldsWhatItTapsAndCountersAnOpponentsAimUnlessTwoIsPaid(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var bears = Put(game, them, "Grizzly Bears");
        var wurm = Put(game, them, "Craw Wurm");
        var icy = Put(game, them, "Icy Manipulator");
        foreach (var seat in game.Players) Stock(game, seat);
        game.SetTurn(you);

        var card = game.Place(you, "Frost Titan", ZoneType.Hand);
        game.AddMana(you, "UUUUUU");
        game.Script(you).QueueTargets([bears]);
        await Send(game, you, card);
        await game.ResolveAsync();
        var titan = you.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == "Frost Titan");
        Assert.True(bears.IsTapped);
        await game.RunTurnAsync(them, 2);
        Assert.True(bears.IsTapped, "it doesn't untap during its controller's next untap step");

        game.SetTurn(you, turn: 3);
        game.Script(them).QueueYesNo(false);
        var murder = await Cast(game, them, "Murder", titan);
        await game.ResolveAsync();
        Assert.True(titan.IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Graveyard, murder.Zone);
        game.Script(them).QueueYesNo(false);
        await ActivateAndResolve(game, them, icy, titan);
        Assert.False(titan.IsTapped);
        // "An opponent controls": your own spell is not asked for anything.
        await CastAndResolve(game, you, "Giant Growth", titan);
        Assert.Equal(9, Power(titan));

        game.SetTurn(you, StepStateType.DeclareAttackers, turn: 5);
        titan.HasSummoningSickness = false;
        game.Script(you).QueueTargets([wurm]);
        await DefendingPlayerDamageInAGameTests.Declare(game, you, (titan, them));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        await game.ResolveAsync();
        Assert.True(wurm.IsTapped);

        game.Script(them).QueueYesNo(true);
        await CastAndResolve(game, them, "Murder", titan);
        Assert.False(titan.IsPresentOnBattlefield);
    }

    // ---- Cephalid Illusionist: anyone's aim mills its controller three; its ability stops one creature's combat damage.

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheIllusionistMillsWhenAimedAtAndStopsCombatDamageToAndFromYourCreature(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var illusionist = Put(game, you, "Cephalid Illusionist");
        var bears = Put(game, you, "Grizzly Bears");
        var wurm = Put(game, them, "Craw Wurm");
        var icy = Put(game, them, "Icy Manipulator");
        for (var i = 0; i < 20; i++) game.Place(you, "Plains", ZoneType.Library);
        int Library() => you.Zones.Library.GetCards().Count();
        game.SetTurn(you);
        illusionist.HasSummoningSickness = false;

        await ActivateAndResolve(game, you, illusionist, bears);
        DamageFunnel.Deal(bears, 5, wurm, combat: true, events: game.Services.EventBus);
        DamageFunnel.Deal(wurm, 2, bears, combat: true, events: game.Services.EventBus);
        Assert.Equal((0, 0), (bears.MarkedDamage, wurm.MarkedDamage));
        DamageFunnel.Deal(wurm, 1, bears, events: game.Services.EventBus);
        Assert.Equal(1, wurm.MarkedDamage);
        Assert.Equal(20, Library());

        await CastAndResolve(game, them, "Giant Growth", illusionist);
        Assert.Equal(17, Library());
        await ActivateAndResolve(game, them, icy, illusionist);
        Assert.Equal(14, Library());
        await CastAndResolve(game, you, "Giant Growth", illusionist);
        Assert.Equal(11, Library());
        await CastAndResolve(game, them, "Giant Growth", bears);
        Assert.Equal(11, Library());
    }
}
