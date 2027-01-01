using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 115.7, 601.2c, 603.2c, 603.3b, 608.2b, 608.2h: abilities that trigger when a permanent or a player becomes the target of a
/// spell or ability, played with the printed cards. Rulings are named by card and date.
/// </summary>
public sealed partial class BecomesTheTargetInAGameTests
{
    internal static TestGame Table(int seats) => seats switch
    {
        2 => new TestGame(),
        3 => new TestGame(carol: new()),
        _ => new TestGame(carol: new(), dave: new()),
    };

    internal static Permanent Put(TestGame game, Player owner, string name) => (Permanent)game.Place(owner, name);

    internal static async Task<Card> Cast(TestGame game, Player caster, string spell, params object[] targets)
    {
        var card = game.Place(caster, spell, ZoneType.Hand);
        game.AddMana(caster, "WWUUBBRRGG");
        game.Script(caster).QueueNextTargets(targets);
        await Send(game, caster, card);
        return card;
    }

    // A spell that says "target creature" in three sentences asks three times.
    private static async Task CastSlots(TestGame game, Player caster, string spell, params object[] slots)
    {
        var card = game.Place(caster, spell, ZoneType.Hand);
        game.AddMana(caster, "WWUUBBRRGG");
        foreach (var slot in slots) game.Script(caster).QueueTargets([slot]);
        await Send(game, caster, card);
    }

    private static async Task Send(TestGame game, Player caster, Card card) =>
        Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(card, [])), $"{card.Name} was not cast: "
            + string.Join("; ", game.Script(caster).UnavailableCasts.Concat(game.Script(caster).ActionsReversed)));

    private static async Task Activate(TestGame game, Player player, Permanent source, params object[] targets)
    {
        game.AddMana(player, "WWUUBBRRGG");
        var ability = source.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility);
        Assert.True(await game.ActivateAsync(player, ability, targets), $"{source.Name} was not activated");
    }

    private static ISpell OnStack(TestGame game, Card card) =>
        game.Services.Stack.GetAll().OfType<ISpell>().Single(s => ReferenceEquals(s.Card, card));

    private static int Power(Permanent permanent) => ((Creature)permanent).Power;

    private static int Toughness(Permanent permanent) => ((Creature)permanent).Toughness;

    private static int Hand(Player player) => player.Zones.Hand.GetCards().Count();

    private static int Counters(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);

    private static void Stock(TestGame game, Player owner)
    {
        for (var i = 0; i < 6; i++) game.Place(owner, "Plains", ZoneType.Library);
    }

    private static IReadOnlyList<Permanent> Tokens(TestGame game, Player controller) =>
        [.. game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(p => p.IsToken && ReferenceEquals(p.Controller ?? p.Owner, controller))];

    // ---- "a creature": Horobi, Cowardice.

    // Horobi, ruling of 2023-04-14: a spell whose only target is destroyed does not resolve.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HorobiDestroysAnyCreatureASpellOrAbilityTargets(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var horobi = Put(game, you, "Horobi, Death's Wail");
        var theirs = Put(game, them, "Grizzly Bears");
        var mine = Put(game, you, "Grizzly Bears");
        var tapped = Put(game, them, "Craw Wurm");
        var wurm = Put(game, them, "Craw Wurm");
        var land = Put(game, them, "Forest");
        var icy = Put(game, you, "Icy Manipulator");
        var second = Put(game, you, "Icy Manipulator");
        game.SetTurn(you);

        await Cast(game, you, "Giant Growth", theirs);
        await game.ResolveAsync();
        await Cast(game, you, "Giant Growth", mine);
        await game.ResolveAsync();
        await Activate(game, you, icy, tapped);
        await game.ResolveAsync();
        await Activate(game, you, second, land);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
        Assert.Equal(ZoneType.Graveyard, mine.Zone);
        Assert.Equal(ZoneType.Graveyard, tapped.Zone);
        Assert.True(wurm.IsPresentOnBattlefield);
        Assert.True(land.IsPresentOnBattlefield);
        Assert.True(land.IsTapped);

        await Cast(game, them, "Lightning Bolt", horobi);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, horobi.Zone);
    }

    // CR 603.3b, 603.6: the ability is independent of the spell that caused it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HorobiStillDestroysWhenTheSpellIsCountered(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Horobi, Death's Wail");
        var theirs = Put(game, them, "Grizzly Bears");
        game.SetTurn(you);

        var growth = await Cast(game, you, "Giant Growth", theirs);
        await Cast(game, them, "Counterspell", OnStack(game, growth));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
    }

    // CR 603.3d: a triggered ability's target becomes a target too.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HorobiTriggersForATriggeredAbilitysTarget(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Horobi, Death's Wail");
        var theirs = Put(game, them, "Grizzly Bears");
        game.SetTurn(you);

        game.Script(you).QueueNextTargets([theirs]);
        game.Enter(you, "Man-o'-War");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
    }

    // CR 608.2b: the creature is gone before the Aura resolves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HorobiRemovesTheCreatureBeforeAnAuraResolves(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Horobi, Death's Wail");
        var theirs = Put(game, them, "Grizzly Bears");
        game.SetTurn(you);

        var aura = await Cast(game, you, "Pacifism", theirs);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    // CR 603.3b: two watchers of one spell go on the stack in APNAP order, so the nonactive player's resolves first.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoWatchersOfOneSpellTriggerOnceEachInApnapOrder(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var horobi = Put(game, you, "Horobi, Death's Wail");
        var defiance = Put(game, them, "Wild Defiance");
        var bears = Put(game, them, "Grizzly Bears");
        game.SetTurn(you);

        await Cast(game, you, "Giant Growth", bears);
        await DefendingPlayerDamageInAGameTests.Announce(game, you);

        var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().Select(firing => firing.Source).ToArray();
        Assert.Equal(2, firings.Length);
        Assert.Contains(horobi, firings);
        Assert.Same(defiance, Assert.IsAssignableFrom<TriggeredAbility>(game.Services.Stack.Top).Source);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bears.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CowardiceReturnsTheTargetedCreatureToItsOwnersHand(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Cowardice");
        var theirs = Put(game, them, "Grizzly Bears");
        var mine = Put(game, you, "Grizzly Bears");
        var land = Put(game, them, "Forest");
        var icy = Put(game, you, "Icy Manipulator");
        var sword = Put(game, you, "Bonesplitter");
        game.SetTurn(you);

        await Cast(game, you, "Giant Growth", theirs);
        await game.ResolveAsync();
        await Activate(game, you, icy, land);
        await game.ResolveAsync();
        await Activate(game, you, sword, mine);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, theirs.Zone);
        Assert.Contains((ICard)theirs, them.Zones.Hand.GetCards());
        Assert.Equal(ZoneType.Hand, mine.Zone);
        Assert.True(land.IsPresentOnBattlefield);
        Assert.Null(sword.AttachedTo);
    }

    // CR 115.7: only a new target becomes a target.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChangingASpellsTargetMakesOnlyTheNewOneATarget(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Shapers' Sanctuary");
        var first = Put(game, you, "Grizzly Bears");
        var skite = Put(game, you, "Spellskite");
        Stock(game, you);
        game.SetTurn(them);

        var growth = await Cast(game, them, "Giant Growth", first);
        game.Script(you).QueueYesNo(true);
        await Activate(game, you, skite, OnStack(game, growth));
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();

        // One card for the spell's own target and one for the new target.
        Assert.Equal(2, Hand(you));
        Assert.Equal(2, Power(first));
        Assert.Equal(3, Power(skite));
    }

    // ---- "a creature you control": Wild Defiance.

    // Wild Defiance, rulings of 2012-05-01: it resolves before the instant or sorcery.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WildDefiancePumpsForInstantsAndSorceriesOnly(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Wild Defiance");
        var bears = Put(game, you, "Grizzly Bears");
        var theirs = Put(game, them, "Grizzly Bears");
        var tim = Put(game, them, "Prodigal Sorcerer");
        game.SetTurn(them);

        await Cast(game, them, "Lightning Bolt", bears);
        await game.ResolveAsync();
        Assert.True(bears.IsPresentOnBattlefield);
        Assert.Equal(5, Power(bears));
        Assert.Equal(5, Toughness(bears));

        await Activate(game, them, tim, bears);
        await game.ResolveAsync();
        Assert.Equal(5, Power(bears));

        await Cast(game, them, "Pacifism", bears);
        await game.ResolveAsync();
        Assert.Equal(5, Power(bears));

        await Cast(game, them, "Lightning Bolt", theirs);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
    }

    // Wild Defiance, ruling of 2012-05-01: once for one spell that names a creature more than once.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WildDefianceTriggersOnceForOneSpellThatNamesACreatureThreeTimes(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        Put(game, you, "Wild Defiance");
        var bears = Put(game, you, "Grizzly Bears");
        game.SetTurn(you);

        await CastSlots(game, you, "Seeds of Strength", bears, bears, bears);
        await game.ResolveAsync();

        Assert.Equal(8, Power(bears));
    }

    // CR 603.2c: each creature of one spell fires once, and "that creature" is its own.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WildDefiancePumpsEachOfTwoCreaturesOfOneSpell(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        Put(game, you, "Wild Defiance");
        var first = Put(game, you, "Grizzly Bears");
        var second = Put(game, you, "Craw Wurm");
        game.SetTurn(you);

        await Cast(game, you, "Symbiosis", first, second);
        await game.ResolveAsync();

        Assert.Equal(7, Power(first));
        Assert.Equal(11, Power(second));
    }

    // CR 707.10c: a copy's targets become targets.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfASpellMakesItsTargetATargetAgain(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        Put(game, you, "Wild Defiance");
        var bears = Put(game, you, "Grizzly Bears");
        game.SetTurn(you);

        var growth = await Cast(game, you, "Giant Growth", bears);
        // The second answer is the copy's new target (CR 707.10c): the same creature.
        game.Script(you).QueueTargets([OnStack(game, growth)]);
        game.Script(you).QueueTargets([bears]);
        game.Script(you).QueueYesNo(true);
        var twincast = game.Place(you, "Twincast", ZoneType.Hand);
        game.AddMana(you, "UU");
        await Send(game, you, twincast);
        await game.ResolveAsync();

        // Giant Growth and Twincast's copy, each with its own +3/+3.
        Assert.Equal(14, Power(bears));
    }

    // CR 400.7, 608.2h: the creature that left and came back is another object.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WildDefianceDoesNotPumpTheObjectThatCameBack(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Wild Defiance");
        var bears = Put(game, you, "Grizzly Bears");
        game.SetTurn(them);

        await Cast(game, them, "Lightning Bolt", bears);
        await Cast(game, you, "Cloudshift", bears);
        await game.ResolveAsync();

        var after = Assert.Single(you.Zones.Battlefield.GetCards().OfType<Creature>());
        Assert.Equal(2, after.Power);
    }

    // ---- "a Cleric creature you control": Daru Spiritualist.

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DaruSpiritualistToughensYourOwnTargetedCleric(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var daru = Put(game, you, "Daru Spiritualist");
        var bears = Put(game, you, "Grizzly Bears");
        var foreign = Put(game, them, "Daru Spiritualist");
        var tim = Put(game, them, "Prodigal Sorcerer");
        game.SetTurn(them);

        await Cast(game, them, "Shock", daru);
        await game.ResolveAsync();
        Assert.True(daru.IsPresentOnBattlefield);
        Assert.Equal(3, Toughness(daru));
        Assert.Equal(1, Power(daru));

        await Activate(game, them, tim, daru);
        await game.ResolveAsync();
        Assert.Equal(5, Toughness(daru));

        await Cast(game, you, "Giant Growth", bears);
        await game.ResolveAsync();
        Assert.Equal(5, Toughness(bears));

        // The other Spiritualist's controller is "you" for its own ability, and yours does not answer for it.
        await Cast(game, you, "Giant Growth", foreign);
        await game.ResolveAsync();
        Assert.Equal(6, Toughness(foreign));
    }

    // ---- "another permanent you control", "an opponent controls": Cloud Cover.

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CloudCoverReturnsAnotherPermanentAnOpponentAimsAt(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var cover = Put(game, you, "Cloud Cover");
        var bears = Put(game, you, "Grizzly Bears");
        var kept = Put(game, you, "Craw Wurm");
        var own = Put(game, you, "Grizzly Bears");
        var land = Put(game, you, "Forest");
        var icy = Put(game, them, "Icy Manipulator");
        game.SetTurn(them);

        await Cast(game, them, "Lightning Bolt", bears);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, bears.Zone);

        await Activate(game, them, icy, land);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, land.Zone);

        await Cast(game, them, "Giant Growth", kept);
        game.Script(you).QueueYesNo(false);
        await game.ResolveAsync();
        Assert.True(kept.IsPresentOnBattlefield);
        Assert.Equal(9, Power(kept));

        await Cast(game, you, "Giant Growth", own);
        await game.ResolveAsync();
        Assert.True(own.IsPresentOnBattlefield);

        await Cast(game, them, "Disenchant", cover);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, cover.Zone);
    }

    // ---- "you may draw a card": Shapers' Sanctuary, Fey Steed.

    // Shapers' Sanctuary, ruling of 2017-09-29: it resolves before the spell or ability.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ShapersSanctuaryDrawsWhenAnOpponentAimsAtYourCreature(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Shapers' Sanctuary");
        var bears = Put(game, you, "Grizzly Bears");
        var second = Put(game, you, "Craw Wurm");
        var theirs = Put(game, them, "Grizzly Bears");
        var land = Put(game, you, "Forest");
        var tim = Put(game, them, "Prodigal Sorcerer");
        var icy = Put(game, them, "Icy Manipulator");
        Stock(game, you);
        game.SetTurn(them);

        await Cast(game, them, "Lightning Bolt", bears);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(1, Hand(you));
        Assert.Equal(ZoneType.Graveyard, bears.Zone);

        await Activate(game, them, tim, second);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(2, Hand(you));
        game.Script(you).DiscardQueuedAnswers();

        await Activate(game, them, icy, land);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        await Cast(game, them, "Giant Growth", theirs);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        await Cast(game, you, "Giant Growth", second);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Equal(2, Hand(you));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FeySteedDrawsForACreatureOrPlaneswalkerAndShieldsAnAttacker(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var steed = Put(game, you, "Fey Steed");
        var bears = Put(game, you, "Grizzly Bears");
        var walker = (Permanent)game.Enter(you, "Jace Beleren");
        var land = Put(game, you, "Forest");
        var icy = Put(game, them, "Icy Manipulator");
        Stock(game, you);
        game.SetTurn(them);

        await Cast(game, them, "Giant Growth", bears);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(1, Hand(you));
        await Cast(game, them, "Lightning Strike", walker);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(2, Hand(you));
        await Activate(game, them, icy, land);
        game.Script(you).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(2, Hand(you));
        game.Script(you).DiscardQueuedAnswers();

        var defender = game.Players[1];
        game.SetTurn(you, StepStateType.DeclareAttackers, turn: 2);
        game.Script(you).QueueNextTargets([bears]);
        await DefendingPlayerDamageInAGameTests.Declare(game, you, ((Permanent)steed, defender), ((Permanent)bears, defender));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        await game.ResolveAsync();

        Assert.True(bears.HasEffectiveKeyword("Indestructible"));
        Assert.False(steed.HasEffectiveKeyword("Indestructible"));
    }

    // ---- tokens: MACO Strike Team, Silverfur Partisan, Swarm Shambler.

    // Released with this batch: its dies line needed the same definition form for a tapped token (CR 110.5b).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GravpackMonoistLeavesATappedRobot(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var monoist = Put(game, you, "Gravpack Monoist");
        game.SetTurn(you);

        await Cast(game, you, "Lightning Bolt", monoist);
        await game.ResolveAsync();

        var robot = Assert.Single(Tokens(game, you));
        Assert.True(robot.IsTapped);
        Assert.Equal((2, 2), (Power(robot), Toughness(robot)));
        Assert.Contains(CardType.Artifact, robot.CardTypes);
    }

    // MACO Strike Team, ruling of 2026-10-07: it resolves even if the spell is countered.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MacoStrikeTeamMakesATappedOfficer(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var team = Put(game, you, "MACO Strike Team");
        game.SetTurn(them);

        var growth = await Cast(game, them, "Giant Growth", team);
        await Cast(game, you, "Counterspell", OnStack(game, growth));
        await game.ResolveAsync();

        var officer = Assert.Single(Tokens(game, you));
        Assert.True(officer.IsTapped);
        Assert.Equal(1, Power(officer));
        Assert.Equal(1, Toughness(officer));
        Assert.Contains(CardSubtype.Officer, officer.Subtypes);
        Assert.Equal(2, Power(team));

        await Cast(game, you, "Giant Growth", team);
        await game.ResolveAsync();
        Assert.Single(Tokens(game, you));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SilverfurPartisanMakesAWolfForAnInstantOrSorcery(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var partisan = Put(game, you, "Silverfur Partisan");
        var bears = Put(game, you, "Grizzly Bears");
        var tim = Put(game, them, "Prodigal Sorcerer");
        Assert.True(partisan.HasEffectiveKeyword("Trample"));
        game.SetTurn(you);

        await Cast(game, you, "Giant Growth", partisan);
        await game.ResolveAsync();
        var wolf = Assert.Single(Tokens(game, you));
        Assert.Equal(2, Power(wolf));
        Assert.Contains(CardSubtype.Wolf, wolf.Subtypes);

        // Another Wolf you control, aimed at by an opponent's instant.
        await Cast(game, them, "Giant Growth", wolf);
        await game.ResolveAsync();
        Assert.Equal(2, Tokens(game, you).Count);

        await Cast(game, you, "Giant Growth", bears);
        await game.ResolveAsync();
        await Activate(game, them, tim, partisan);
        await game.ResolveAsync();
        game.SetTurn(them);
        await Cast(game, them, "Pacifism", partisan);
        await game.ResolveAsync();
        Assert.Equal(2, Tokens(game, you).Count);
    }

    // Swarm Shambler, rulings of 2020-09-25: one Insect however many counters, and once for one spell that names the creature
    // more than once.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SwarmShamblerMakesAnInsectWhenAnOpponentsSpellAimsAtACreatureWithACounter(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var bears = Put(game, you, "Grizzly Bears");
        var tim = Put(game, them, "Prodigal Sorcerer");
        game.SetTurn(you);
        var shambler = (Permanent)game.Enter(you, "Swarm Shambler");
        await game.ResolveAsync();
        Assert.Equal(1, Counters(shambler));
        shambler.ClearSummoningSickness();
        await Activate(game, you, shambler);
        await game.ResolveAsync();
        Assert.Equal(2, Counters(shambler));

        await CastSlots(game, them, "Seeds of Strength", shambler, shambler, shambler);
        await game.ResolveAsync();
        Assert.Equal(1, Power(Assert.Single(Tokens(game, you))));

        await Cast(game, them, "Giant Growth", bears);
        await game.ResolveAsync();
        await Cast(game, you, "Giant Growth", shambler);
        await game.ResolveAsync();
        await Activate(game, them, tim, shambler);
        await game.ResolveAsync();
        Assert.Single(Tokens(game, you));

        game.SetTurn(them);
        await Cast(game, them, "Pacifism", shambler);
        await game.ResolveAsync();
        Assert.Equal(2, Tokens(game, you).Count);
    }

    // ---- hosts: Crystallization, Spinal Graft.

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CrystallizationExilesItsCreatureWhenSomethingLaterAimsAtIt(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var bears = Put(game, them, "Grizzly Bears");
        var wurm = Put(game, them, "Craw Wurm");
        game.SetTurn(you);

        var aura = await Cast(game, you, "Crystallization", bears);
        await game.ResolveAsync();
        // Its own cast does not count: the Aura is not yet attached to anything.
        Assert.True(bears.IsPresentOnBattlefield);
        Assert.Same(bears, ((Permanent)aura).AttachedTo);
        Assert.False(Majik.Core.Combat.BlockLegality.CanAttack((Creature)bears, out _));

        await Cast(game, you, "Giant Growth", wurm);
        await game.ResolveAsync();
        Assert.True(bears.IsPresentOnBattlefield);

        await Cast(game, them, "Giant Growth", bears);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, bears.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    // Crystallization, ruling of 2009-05-01: the creature is exiled even if the Aura has left.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CrystallizationStillExilesAfterTheAuraIsDestroyed(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var bears = Put(game, them, "Grizzly Bears");
        var icy = Put(game, you, "Icy Manipulator");
        game.SetTurn(you);
        var aura = (Permanent)await Cast(game, you, "Crystallization", bears);
        await game.ResolveAsync();

        await Activate(game, you, icy, bears);
        await Cast(game, them, "Disenchant", aura);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Equal(ZoneType.Exile, bears.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SpinalGraftDestroysItsCreatureAndItCannotBeRegenerated(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var skeletons = Put(game, you, "Drudge Skeletons");
        game.SetTurn(you);

        await Cast(game, you, "Spinal Graft", skeletons);
        await game.ResolveAsync();
        Assert.True(skeletons.IsPresentOnBattlefield);
        Assert.Equal(4, Power(skeletons));
        Assert.Equal(4, Toughness(skeletons));

        await Activate(game, you, skeletons);
        await game.ResolveAsync();
        await Cast(game, them, "Giant Growth", skeletons);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, skeletons.Zone);
    }

    // ---- "other than that creature": Pawpatch Recruit.

    // Pawpatch Recruit, ruling of 2024-07-26: once for one spell that names a creature more than once.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PawpatchRecruitPutsACounterOnAnotherCreature(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var recruit = Put(game, you, "Pawpatch Recruit");
        var bears = Put(game, you, "Grizzly Bears");
        Assert.True(recruit.HasEffectiveKeyword("Trample"));
        game.SetTurn(them);

        await Cast(game, them, "Giant Growth", bears);
        game.Script(you).QueueNextTargets([recruit]);
        await game.ResolveAsync();
        Assert.Equal(1, Counters(recruit));
        Assert.Equal(0, Counters(bears));

        // Aimed at the Recruit: the counter goes on another creature.
        await Cast(game, them, "Giant Growth", recruit);
        game.Script(you).QueueNextTargets([bears]);
        await game.ResolveAsync();
        Assert.Equal(1, Counters(bears));
        Assert.Equal(1, Counters(recruit));

        // Your own spell does nothing.
        await Cast(game, you, "Giant Growth", bears);
        await game.ResolveAsync();
        Assert.Equal(1, Counters(bears));
        Assert.Equal(1, Counters(recruit));

        await CastSlots(game, them, "Seeds of Strength", bears, bears, bears);
        game.Script(you).QueueNextTargets([recruit]);
        await game.ResolveAsync();
        Assert.Equal(2, Counters(recruit));

        // An opponent's spell aimed at their own creature does nothing.
        await Cast(game, them, "Giant Growth", Put(game, them, "Grizzly Bears"));
        await game.ResolveAsync();
        Assert.Equal(2, Counters(recruit));
        Assert.Equal(1, Counters(bears));
    }

    // CR 603.3d: without another creature there is no target and nothing goes on the stack.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PawpatchRecruitAloneGetsNoCounterWhenAimedAt(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var recruit = Put(game, you, "Pawpatch Recruit");
        Put(game, them, "Grizzly Bears");
        game.SetTurn(them);

        await Cast(game, them, "Giant Growth", recruit);
        await game.ResolveAsync();

        Assert.Equal(0, Counters(recruit));
    }

    // Pawpatch Recruit, ruling of 2024-07-26: offspring makes one 1/1 copy.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PawpatchRecruitsOffspringMakesAOneOneCopy(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var card = (Permanent)game.Place(you, "Pawpatch Recruit", ZoneType.Hand);
        game.AddMana(you, "2G");
        await PrintedOffspringInAGameTests.Cast(game, you, card, pay: true);
        await game.ResolveAsync();

        Assert.True(card.IsPresentOnBattlefield);
        var copy = Assert.Single(Tokens(game, you));
        Assert.Equal("Pawpatch Recruit", copy.Name);
        Assert.Contains(CardSubtype.Rabbit, copy.Subtypes);
        Assert.Equal(1, Power(copy));
        Assert.Equal(1, Toughness(copy));
        Assert.True(copy.HasEffectiveKeyword("Trample"));
    }

    // ---- "a spell": Venerated Rotpriest.

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VeneratedRotpriestPoisonsAnOpponentWhenASpellAimsAtYourCreature(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var priest = Put(game, you, "Venerated Rotpriest");
        var bears = Put(game, you, "Grizzly Bears");
        var theirs = Put(game, them, "Grizzly Bears");
        var tim = Put(game, them, "Prodigal Sorcerer");
        game.SetTurn(you);

        await Cast(game, you, "Giant Growth", bears);
        game.Script(you).QueueNextTargets([them]);
        await game.ResolveAsync();
        Assert.Equal(1, them.PoisonCounters);

        game.SetTurn(them);
        await Cast(game, them, "Pacifism", bears);
        game.Script(you).QueueNextTargets([them]);
        await game.ResolveAsync();
        Assert.Equal(2, them.PoisonCounters);

        await Cast(game, you, "Giant Growth", theirs);
        await game.ResolveAsync();
        await Activate(game, them, tim, priest);
        await game.ResolveAsync();
        Assert.Equal(2, them.PoisonCounters);

        // Toxic 1.
        var defender = game.Players[1];
        var poison = defender.PoisonCounters;
        var attacker = Put(game, you, "Venerated Rotpriest");
        foreach (var player in game.Players) Stock(game, player);
        game.Script(you).DiscardQueuedAnswers();
        game.Script(you).QueueAttackers(new CombatPlan([new((Creature)attacker, defender)]));
        await game.RunTurnAsync(you);
        Assert.Equal(poison + 1, defender.PoisonCounters);
    }

    // ---- "you and/or at least one permanent you control": Leyline of Combustion.

    // Leyline of Combustion, rulings of 2019-07-12: once for one spell that names you and your permanents.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LeylineOfCombustionBurnsTheOpponentWhoAimsAtYouOrYours(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Leyline of Combustion");
        var wurm = Put(game, you, "Craw Wurm");
        var theirs = Put(game, them, "Craw Wurm");
        game.SetTurn(them);
        var life = them.LifeTotal;
        var bystander = game.Players[1].LifeTotal;

        await Cast(game, them, "Shock", wurm);
        await game.ResolveAsync();
        Assert.Equal(life - 2, them.LifeTotal);

        await Cast(game, them, "Shock", you);
        await game.ResolveAsync();
        Assert.Equal(life - 4, them.LifeTotal);

        await Cast(game, them, "Forked Bolt", you, wurm);
        await game.ResolveAsync();
        Assert.Equal(life - 6, them.LifeTotal);

        await Cast(game, them, "Shock", theirs);
        await game.ResolveAsync();
        await Cast(game, you, "Shock", wurm);
        await game.ResolveAsync();
        Assert.Equal(life - 6, them.LifeTotal);
        if (seats > 2) Assert.Equal(bystander, game.Players[1].LifeTotal);
    }

    // ---- "a player or permanent", "an ability you control": Loki.

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LokiDrawsOnceEachTurnForYourAbilitysTarget(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Loki, God of Mischief");
        var land = Put(game, them, "Forest");
        var icy = Put(game, you, "Icy Manipulator");
        var second = Put(game, you, "Icy Manipulator");
        var theirs = Put(game, them, "Icy Manipulator");
        var mine = Put(game, you, "Forest");
        Stock(game, you);
        game.SetTurn(you);

        await Cast(game, you, "Lightning Bolt", them);
        await game.ResolveAsync();
        await Activate(game, them, theirs, mine);
        await game.ResolveAsync();
        Assert.Equal(0, Hand(you));

        await Activate(game, you, icy, land);
        await game.ResolveAsync();
        Assert.Equal(1, Hand(you));
        await Activate(game, you, second, land);
        await game.ResolveAsync();
        Assert.Equal(1, Hand(you));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LokiCountsAPlayerAsATarget(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Loki, God of Mischief");
        var tim = Put(game, you, "Prodigal Sorcerer");
        Stock(game, you);
        game.SetTurn(you);

        await Activate(game, you, tim, them);
        await game.ResolveAsync();

        Assert.Equal(1, Hand(you));
    }

    // ---- The moment it became the target, whatever happens next.

    // CR 601.2c, 601.2h: targets are chosen before costs are paid, so a watcher, or the named creature, given up for that very
    // spell has triggered already.
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ACreatureSacrificedForTheSpellThatAimsHasTriggeredAlready(int seats, bool watcher)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var rotpriest = Put(game, you, "Venerated Rotpriest");
        Put(game, you, "Wild Defiance");
        var bears = Put(game, you, "Grizzly Bears");
        var splinters = game.Place(you, "Bone Splinters", ZoneType.Hand);
        game.AddMana(you, "B");
        game.SetTurn(you);
        game.Script(you).QueueTargets([bears]);
        game.Script(you).QueueChoice(_ => [watcher ? rotpriest : bears]);
        game.Script(you).QueueTargets([them]);

        await Send(game, you, splinters);
        await game.ResolveAsync();

        Assert.Equal(1, them.PoisonCounters);
        Assert.Equal(ZoneType.Graveyard, bears.Zone);
        Assert.Equal(watcher ? ZoneType.Graveyard : ZoneType.Battlefield, rotpriest.Zone);
    }

    // CR 603.2c: three watchers and three creatures of one spell are nine firings, each about its own creature.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachOfThreeCreaturesOfOneSpellIsItsOwnFirings(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var clerics = Enumerable.Range(1, 3).Select(_ => Put(game, you, "Daru Spiritualist")).ToArray();
        game.SetTurn(you);

        await CastSlots(game, you, "Seeds of Strength", clerics[0], clerics[1], clerics[2]);
        await game.ResolveAsync();

        Assert.All(clerics, cleric => Assert.Equal((2, 8), (Power(cleric), Toughness(cleric))));
    }

    // CR 715.3b: the Adventure half is the instant it is on the stack.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAdventureHalfIsAnInstantSpell(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        Put(game, you, "Wild Defiance");
        var bears = Put(game, you, "Grizzly Bears");
        var giant = game.Place(you, "Bonecrusher Giant", ZoneType.Hand);
        game.AddMana(you, "RR");
        game.SetTurn(you);
        game.Script(you).QueueTargets([bears]);

        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(giant, [],
            AlternativeCost: new Majik.Core.Costs.AdventureAlternativeCost(giant.AdventureSpec!))));
        await game.ResolveAsync();

        Assert.True(bears.IsPresentOnBattlefield);
        Assert.Equal((5, 5), (Power(bears), Toughness(bears)));
    }

    // CR 109.5, 603.3a: "you" is whoever controls the watcher as the creature becomes the target.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenWatcherWatchesItsNewControllersCreatures(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        var maco = Put(game, you, "MACO Strike Team");
        var mine = Put(game, you, "Grizzly Bears");
        var theirs = Put(game, them, "Grizzly Bears");
        game.SetTurn(them);

        await Cast(game, them, "Act of Treason", maco);
        await game.ResolveAsync();
        Assert.Single(Tokens(game, you));

        await Cast(game, them, "Giant Growth", mine);
        await game.ResolveAsync();
        Assert.Single(Tokens(game, you));
        Assert.Empty(Tokens(game, them));

        await Cast(game, you, "Giant Growth", theirs);
        await game.ResolveAsync();
        Assert.Single(Tokens(game, you));
        Assert.Single(Tokens(game, them));
    }

    // CR 603.5: two permanents of one spell are two questions, and each names its own.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CloudCoverAsksAboutEachPermanentByName(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var them = game.Players[^1];
        Put(game, you, "Cloud Cover");
        var bears = Put(game, you, "Grizzly Bears");
        var wurm = Put(game, you, "Craw Wurm");
        game.SetTurn(them);
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueYesNo(true);

        await Cast(game, them, "Symbiosis", bears, wurm);
        await game.ResolveAsync();

        Assert.Equal(["Cloud Cover: return Craw Wurm to its owner's hand?", "Cloud Cover: return Grizzly Bears to its owner's hand?"],
            game.Script(you).YesNoAsked.Order(StringComparer.Ordinal));
        Assert.Equal((ZoneType.Hand, ZoneType.Hand), (bears.Zone, wurm.Zone));
    }
}
