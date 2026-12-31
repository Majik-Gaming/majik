using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.Api.Tests.WholeCards;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Whose damage a shield for the rest of the turn stops when the board changes after it resolved.</summary>
[OwnCardRows("whose damage is stopped after the board has changed")]
public sealed class TurnDamageRulesInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static async Task Cast(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, game.Place(caster, name, ZoneType.Hand), targets));
        await game.ResolveAsync();
    }

    private static ActivatedAbility Shield(Permanent permanent) => Assert.Single(permanent.Abilities.OfType<ActivatedAbility>(),
        ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.PreventAllDamageThisTurn });

    private static IEnumerable<object> Legal(TestGame game, IReadOnlyList<TargetSpec> targets, Card source) =>
        TargetEvaluator.Candidates(Assert.Single(targets), game.Context(game.Alice), new TargetChooser(game.Alice, source));

    private static void Color(TestGame game, Permanent card, ManaColor color) =>
        game.Services.Effects.Register(ColorEffects.SetColors(card, Selector.Source, [color]));

    // CR 611.2c: the effect changes no characteristics, so the group is read at each hit.
    [Fact]
    public async Task TheGroupIsReadAtEachHit()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var dave = game.Players[^1];
        var changing = Put(game, dave, "Hill Giant");
        var conclave = Put(game, dave, "Treetop Village");
        var mutavault = Put(game, dave, "Mutavault");
        await Cast(game, game.Alice, "Hunter's Ambush", "2G");
        var later = Put(game, dave, "Air Elemental");
        using var scope = game.Game.EnterScope();
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, later, combat: true));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, changing, combat: true));
        Color(game, changing, ManaColor.Green);
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, changing, combat: true));
        // A land is no creature yet; then one is green and the other has no color.
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, mutavault, combat: true));
        game.AddMana(dave, "2G");
        foreach (var land in new[] { conclave, mutavault })
            Assert.True(await game.ActivateAsync(dave, land.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility)));
        await game.ResolveAsync();
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, conclave, combat: true));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, mutavault, combat: true));
    }

    [Fact]
    public async Task ACounterTakesACreatureOutOfHindervines()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(2);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        await Cast(game, game.Alice, "Hindervines", "2G");
        using var scope = game.Game.EnterScope();
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, bears, combat: true));
        CountersService.Add(bears, CounterType.PlusOnePlusOne);
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, bears, combat: true));
    }

    // CR 109.2, 109.2c: "creatures" are permanents, "sources" are spells too.
    [Theory]
    [InlineData("Luminesce", "W", "Prodigal Sorcerer", 0, 1)]
    [InlineData("Luminesce", "W", "Prodigal Pyromancer", 0, 0)]
    [InlineData("Repel the Abominable", "1W", "Rootwater Hunter", 0, 0)]
    [InlineData("Repel the Abominable", "1W", "Prodigal Pyromancer", 0, 1)]
    [InlineData("Ethereal Haze", "W", "Prodigal Pyromancer", 2, 0)]
    public async Task SpellsAndAbilitiesAreSourcesToo(string shield, string mana, string pingerName, int bolted, int pinged)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var dave = game.Players[^1];
        var pinger = Put(game, dave, pingerName);
        await Cast(game, game.Alice, shield, mana);
        var life = game.Alice.LifeTotal;
        await Cast(game, dave, "Shock", "R", game.Alice);
        Assert.Equal(life - bolted, game.Alice.LifeTotal);
        life = game.Alice.LifeTotal;
        Assert.True(await game.ActivateAsync(dave, Assert.Single(pinger.Abilities.OfType<IActivatedAbility>()), game.Alice));
        await game.ResolveAsync();
        Assert.Equal(life - pinged, game.Alice.LifeTotal);
    }

    private static async Task Combat(TestGame game, Player attacking, Player defending, (string Name, string Mana, object[] Targets) spell,
        Permanent[] attackers, params (Permanent Blocker, Permanent Attacker)[] blocks)
    {
        var card = game.Place(defending, spell.Name, ZoneType.Hand);
        foreach (var player in game.Players)
            for (var i = 0; i < 3; i++) game.Place(player, "Wastes", ZoneType.Library);
        game.Script(attacking).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, defending))]));
        game.Script(defending).QueueBlockers(new BlockPlan([.. blocks.Select(b => new BlockerDeclaration(b.Blocker, b.Attacker))]));
        if (spell.Targets.Length > 0) game.Script(defending).QueueTargets(spell.Targets);
        game.Script(defending).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.AddMana(defending, spell.Mana);
            return new PriorityAction.CastSpell(card, []);
        });
        await game.RunTurnAsync(attacking);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    // CR 615.6: prevented damage never happened, so nothing that follows from damage does. The next turn is as usual (CR 514.2).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PreventedCombatDamageHasNoConsequences(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var (alice, foe) = (game.Alice, game.Players[^1]);
        Permanent[] attackers = [.. new[] { "Vampire Nighthawk", "Blighted Agent", "Scroll Thief", "Boggart Ram-Gang" }.Select(name => Put(game, foe, name))];
        var wall = Put(game, alice, "Wall of Stone");
        var (life, theirs) = (alice.LifeTotal, foe.LifeTotal);
        await Combat(game, foe, alice, ("Ethereal Haze", "W", []), attackers, (wall, attackers[3]));
        Assert.Equal((life, theirs, 0, 0), (alice.LifeTotal, foe.LifeTotal, alice.PoisonCounters, wall.Counters.Total));
        Assert.Single(foe.Zones.Hand.GetCards());
        Assert.Empty(game.Services.Replacements.Registered<DamageIntent>().OfType<TurnDamageShield>());

        foreach (var attacker in attackers) attacker.Untap();
        game.Script(foe).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, alice))]));
        game.Script(alice).QueueBlockers(new BlockPlan([new BlockerDeclaration(wall, attackers[3])]));
        await game.RunTurnAsync(foe, 4);
        Assert.Equal((life - 3, theirs + 2, 1, 3), (alice.LifeTotal, foe.LifeTotal, alice.PoisonCounters, wall.Counters.Total));
        Assert.Equal(3, foe.Zones.Hand.Count);
    }

    // CR 702.19b: a trampler still has to assign lethal damage to a blocker that takes none.
    [Fact]
    public async Task TrampleRunsOverAProtectedBlocker()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var foe = game.Players[^1];
        var trampler = Put(game, foe, "Colossal Dreadmaw");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var life = game.Alice.LifeTotal;
        await Combat(game, foe, game.Alice, ("Indestructible Aura", "W", [bears]), [trampler], (bears, trampler));
        Assert.Equal(life - 4, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, bears.Zone);
    }

    // CR 615.12 and 616.1: damage that can't be prevented is dealt whichever came first; a doubler changes nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnpreventableAndDoubledDamage(bool skullcrackFirst)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var foe = game.Players[^1];
        Put(game, foe, "Gratuitous Violence");
        var giant = Put(game, foe, "Hill Giant");
        if (skullcrackFirst) await Cast(game, foe, "Skullcrack", "1R", game.Bob);
        await Cast(game, game.Alice, "Safe Passage", "2W");
        using var scope = game.Game.EnterScope();
        if (!skullcrackFirst)
        {
            Assert.Equal(0, DamageFunnel.Deal(game.Alice, 3, giant, combat: true));
            Assert.Equal(6, DamageFunnel.Deal(game.Bob, 3, giant, combat: true));
            await Cast(game, foe, "Skullcrack", "1R", game.Bob);
        }
        Assert.Equal(6, DamageFunnel.Deal(game.Alice, 3, giant, combat: true));
    }

    [Fact]
    public async Task ASecondCombatIsCoveredToo()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(2);
        var (alice, foe) = (game.Alice, game.Bob);
        var giant = Put(game, foe, "Hill Giant");
        foreach (var player in game.Players) game.Place(player, "Wastes", ZoneType.Library);
        var fog = game.Place(alice, "Commencement of Festivities", ZoneType.Hand);
        var again = game.Place(foe, "Relentless Assault", ZoneType.Hand);
        game.Script(foe).QueueAttackers(new CombatPlan([new AttackerDeclaration(giant, alice)]));
        game.Script(foe).QueueAttackers(new CombatPlan([new AttackerDeclaration(giant, alice)]));
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ => { game.AddMana(alice, "1G"); return new PriorityAction.CastSpell(fog, []); });
        game.Script(foe).QueuePriorityAt(StepStateType.PostCombatMain, _ => { game.AddMana(foe, "2RR"); return new PriorityAction.CastSpell(again, []); });
        var attacks = game.Record<Majik.Core.Domain.DomainEvents.CreatureAttacksEvent>();
        var life = alice.LifeTotal;
        await game.RunTurnAsync(foe);
        Assert.Equal(2, attacks.Count);
        Assert.Equal(life, alice.LifeTotal);
    }

    // CR 608.2h: a source that has left is judged as it last existed.
    [Theory]
    [InlineData("Prodigal Pyromancer", true, 0)]
    [InlineData("Thornwind Faeries", true, 1)]
    [InlineData("Prodigal Pyromancer", false, 1)]
    public async Task TheCarpetJudgesASourceThatHasLeft(string pinger, bool attacks, int dealt)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var foe = game.Players[^1];
        var source = Put(game, foe, pinger);
        var carpet = Put(game, game.Alice, "Al-abara's Carpet");
        game.SetTurn(foe, StepStateType.DeclareAttackers);
        LiveAttack.Declare(foe, game.Alice, attacks ? source : Put(game, foe, "Hill Giant"));
        game.AddMana(game.Alice, "5");
        Assert.True(await game.ActivateAsync(game.Alice, Shield(carpet)));
        await game.ResolveAsync();
        Assert.True(await game.ActivateAsync(foe, Assert.Single(source.Abilities.OfType<IActivatedAbility>()), game.Alice));
        game.Leave(source, ZoneType.Graveyard);
        var life = game.Alice.LifeTotal;
        await game.ResolveAsync();
        Assert.Equal(life - dealt, game.Alice.LifeTotal);
    }

    // The same for what combat-only shields ask, on the last known object.
    [Theory]
    [InlineData("Tanglesap", "1G", "Hill Giant", "Colossal Dreadmaw")]
    [InlineData("Hindervines", "2G", "Hill Giant", "Grizzly Bears")]
    [InlineData("Vine Snare", "2G", "Hill Giant", "Colossal Dreadmaw")]
    [InlineData("Snag", "3G", "Hill Giant", "Rumbling Baloth")]
    public async Task ACombatShieldJudgesTheLastKnownObject(string shield, string mana, string stopped, string spared)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var foe = game.Players[^1];
        var (a, b) = (Put(game, foe, stopped), Put(game, foe, spared));
        if (shield == "Hindervines") CountersService.Add(b, CounterType.PlusOnePlusOne);
        var wall = Put(game, game.Alice, "Wall of Stone");
        game.SetTurn(foe, StepStateType.DeclareBlockers);
        LiveAttack.Declare(foe, game.Alice, a, b);
        if (shield == "Snag") LiveAttack.Block(wall, b); else LiveAttack.NoBlocks(foe);
        await Cast(game, game.Alice, shield, mana);
        using var scope = game.Game.EnterScope();
        var (oldA, oldB) = (a.Ref, b.Ref);
        game.Leave(a, ZoneType.Graveyard);
        game.Leave(b, ZoneType.Graveyard);
        Assert.Null(game.Services.Replacements.Apply(Hit(a, oldA)));
        Assert.NotNull(game.Services.Replacements.Apply(Hit(b, oldB)));

        DamageIntent Hit(Card card, ObjectRef old) =>
            new(card, 1, TargetPlayer: game.Alice) { IsCombatDamage = true, SourceInfo = DamageSourceInfo.Of(card, old) };
    }

    // CR 609.7a, 609.7b.
    [Fact]
    public async Task AChosenRedSourceIsAskedForItsColorAgain()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var foe = game.Players[^1];
        var giant = Put(game, foe, "Hill Giant");
        var tender = Put(game, game.Alice, "Burrenton Forge-Tender");
        game.Script(game.Alice).QueueFromPile(giant);
        Assert.True(await game.ActivateAsync(game.Alice, Shield(tender)));
        await game.ResolveAsync();
        using var scope = game.Game.EnterScope();
        Assert.Equal(0, DamageFunnel.Deal(game.Bob, 1, giant));
        var blue = ColorEffects.SetColors(giant, Selector.Source, [ManaColor.Blue]);
        game.Services.Effects.Register(blue);
        Assert.Equal(1, DamageFunnel.Deal(game.Bob, 1, giant));
        game.Services.Effects.Unregister(blue);
        Assert.Equal(0, DamageFunnel.Deal(game.Bob, 1, giant));
    }

    [Fact]
    public async Task AChosenCreatureSpellIsStillTheSourceAsAPermanent()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var foe = game.Players[^1];
        var tender = Put(game, game.Alice, "Burrenton Forge-Tender");
        game.SetTurn(foe);
        var giant = game.Place(foe, "Hill Giant", ZoneType.Hand);
        await CannotBeCounteredGames.Cast(game, foe, giant, "3R");
        game.Script(game.Alice).QueueFromPile(giant);
        Assert.True(await game.ActivateAsync(game.Alice, Shield(tender)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, giant.Zone);
        using var scope = game.Game.EnterScope();
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, giant));
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, Put(game, foe, "Hill Giant")));
    }

    [Fact]
    public async Task AChosenSourceMayHaveLeftWhileItsAbilityWaits()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var (alice, bob, carol, dave) = (game.Alice, game.Bob, game.Carol, game.Players[^1]);
        var fanatic = Put(game, carol, "Mogg Fanatic");
        Assert.True(await game.ActivateAsync(carol, Assert.Single(fanatic.Abilities.OfType<IActivatedAbility>()), dave));
        Assert.Equal(ZoneType.Graveyard, fanatic.Zone);
        game.Script(alice).QueueFromPile(fanatic);
        await Cast(game, alice, "Pay No Heed", "W");
        Assert.Equal(20, dave.LifeTotal);
        // Chosen before, it can be chosen again, and it is another object when it comes back (CR 400.7).
        game.Script(bob).QueueFromPile(pile => { Assert.Contains(fanatic, pile); return fanatic; });
        await Cast(game, bob, "Pay No Heed", "W");
        game.Place(carol, fanatic);
        using var scope = game.Game.EnterScope();
        Assert.Equal(1, DamageFunnel.Deal(dave, 1, fanatic));
    }

    // CR 400.7: "other creatures" after the Frog came back as another object.
    [Fact]
    public async Task HazeFrogThatReturnsIsAnotherCreature()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(2);
        var frog = (Permanent)await game.EnterAsync(game.Alice, "Haze Frog");
        await game.ResolveAsync();
        using var scope = game.Game.EnterScope();
        Assert.Equal(1, DamageFunnel.Deal(game.Bob, 1, frog, combat: true));
        game.Leave(frog, ZoneType.Exile);
        game.Place(game.Alice, frog);
        Assert.Equal(0, DamageFunnel.Deal(game.Bob, 1, frog, combat: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StonewiseFortifierNamesTwoObjects(bool attackerLeaves)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var foe = game.Players[^1];
        var fortifier = Put(game, game.Alice, "Stonewise Fortifier");
        var giant = Put(game, foe, "Hill Giant");
        game.AddMana(game.Alice, "4W");
        Assert.True(await game.ActivateAsync(game.Alice, Shield(fortifier), giant));
        await game.ResolveAsync();
        using var scope = game.Game.EnterScope();
        fortifier.ChangeController(game.Bob);
        Assert.Equal(0, DamageFunnel.Deal(fortifier, 1, giant));
        var gone = attackerLeaves ? giant : fortifier;
        game.Leave(gone, ZoneType.Exile);
        game.Place(gone.Owner!, gone);
        Assert.Equal(1, DamageFunnel.Deal(fortifier, 1, giant));
    }

    // The heroic trigger covers the creature it was put on the stack for (CR 113.7a, 400.7).
    [Theory]
    [InlineData("stolen", 0)]
    [InlineData("returned", 1)]
    [InlineData("stays", 0)]
    public async Task FavoredHopliteCoversItself(string what, int dealt)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var foe = game.Players[^1];
        var hoplite = Put(game, game.Alice, "Favored Hoplite");
        var giant = Put(game, foe, "Hill Giant");
        await CannotBeCounteredGames.Cast(game, game.Alice, game.Place(game.Alice, "Giant Growth", ZoneType.Hand), "G", hoplite);
        using var scope = game.Game.EnterScope();
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        if (what == "stolen") hoplite.ChangeController(foe);
        if (what == "returned") { game.Leave(hoplite, ZoneType.Exile); game.Place(game.Alice, hoplite); }
        await game.ResolveAsync();
        Assert.Equal(dealt, DamageFunnel.Deal(hoplite, 1, giant));
    }

    // CR 109.5: "you" is who resolved it; "creatures you control" follows control.
    [Fact]
    public async Task YouAreWhoResolvedItAtFourSeats()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var (alice, bob, carol, dave) = (game.Alice, game.Bob, game.Carol, game.Players[^1]);
        var mine = Put(game, alice, "Grizzly Bears");
        var theirs = Put(game, dave, "Hill Giant");
        var third = Put(game, carol, "Hill Giant");
        await Cast(game, alice, "Eerie Interference", "2W");
        await Cast(game, bob, "Thwart the Enemy", "2G");
        using var scope = game.Game.EnterScope();
        Assert.Equal(0, DamageFunnel.Deal(dave, 1, third));
        var ownsNow = Put(game, bob, "Hill Giant");
        Assert.Equal(1, DamageFunnel.Deal(dave, 1, ownsNow));
        Assert.Equal(0, DamageFunnel.Deal(mine, 1, ownsNow));
        mine.ChangeController(carol);
        Assert.Equal(1, DamageFunnel.Deal(mine, 1, ownsNow));
        ownsNow.ChangeController(dave);
        Assert.Equal(0, DamageFunnel.Deal(carol, 1, ownsNow));
        // The effect lasts when its player has left (CR 611.2a, 800.4i).
        game.Game.Leave(bob, LeaveReason.Conceded);
        Assert.Equal(0, DamageFunnel.Deal(carol, 1, theirs));
        game.Game.Leave(alice, LeaveReason.Conceded);
        Assert.Equal(0, DamageFunnel.Deal(carol, 1, theirs));
    }

    [Fact]
    public async Task PackLeaderCoversTheDogsYouControlThen()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var (alice, foe) = (game.Alice, game.Players[^1]);
        foreach (var player in game.Players) game.Place(player, "Wastes", ZoneType.Library);
        var leader = Put(game, alice, "Pack Leader");
        var dog = Put(game, alice, "Alpine Watchdog");
        var bears = Put(game, alice, "Grizzly Bears");
        Permanent[] blockers = [.. Enumerable.Range(0, 3).Select(_ => Put(game, foe, "Rumbling Baloth"))];
        game.Script(alice).QueueAttackers(new CombatPlan([.. new[] { leader, dog, bears }.Select(a => new AttackerDeclaration(a, foe))]));
        game.Script(foe).QueueBlockers(new BlockPlan([new(blockers[0], leader), new(blockers[1], dog), new(blockers[2], bears)]));
        await game.RunTurnAsync(alice);
        Assert.Equal((ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Graveyard), (leader.Zone, dog.Zone, bears.Zone));
    }

    // CR 509.1h, 506.3d: blocked stays blocked; one that arrives attacking after blocks is unblocked.
    [Fact]
    public async Task SnagAndBenalishMissionaryReadBlockedAndUnblocked()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var foe = game.Players[^1];
        var (first, second) = (Put(game, foe, "Hill Giant"), Put(game, foe, "Rumbling Baloth"));
        var wall = Put(game, game.Alice, "Wall of Stone");
        var missionary = Put(game, game.Alice, "Benalish Missionary");
        game.SetTurn(foe, StepStateType.DeclareAttackers);
        LiveAttack.Declare(foe, game.Alice, first, second);
        await Cast(game, game.Alice, "Snag", "3G");
        using var scope = game.Game.EnterScope();
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, second, combat: true));
        LiveAttack.Block(wall, first);
        game.SetTurn(foe, StepStateType.DeclareBlockers);
        game.Leave(wall, ZoneType.Graveyard);
        var late = Put(game, foe, "Air Elemental");
        game.Game.Combat!.PutAttacking(late, AttackTarget.Player(game.Alice));
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, first, combat: true));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, second, combat: true));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, late, combat: true));
        game.AddMana(game.Alice, "1W");
        Assert.True(await game.ActivateAsync(game.Alice, Shield(missionary), first));
        await game.ResolveAsync();
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, first, combat: true));
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, first));
    }

    // CR 509.1h: a creature stays blocked when its blocker has left; one that isn't attacking was never blocked.
    [Fact]
    public async Task SmiteDestroysOnlyABlockedCreature()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var foe = game.Players[^1];
        var (blocked, unblocked, home) = (Put(game, foe, "Hill Giant"), Put(game, foe, "Rumbling Baloth"), Put(game, foe, "Grizzly Bears"));
        var wall = Put(game, game.Alice, "Wall of Stone");
        game.SetTurn(foe, StepStateType.DeclareBlockers);
        LiveAttack.Declare(foe, game.Alice, blocked, unblocked);
        LiveAttack.Block(wall, blocked);
        game.Leave(wall, ZoneType.Graveyard);
        var spell = game.Place(game.Alice, "Smite", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        Assert.Equal<object>([blocked], Legal(game, ((Card)spell).Definition!.Faces[0].Spell!.Targets, (Card)spell));
        Assert.True(await game.CastAsync(game.Alice, spell, blocked));
        await game.ResolveAsync();
        Assert.Equal((ZoneType.Graveyard, ZoneType.Battlefield, ZoneType.Battlefield), (blocked.Zone, unblocked.Zone, home.Zone));
    }

    [Fact]
    public async Task KitsuneHealerCoversALegendaryCreatureForTheWholeTurn()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var foe = game.Players[^1];
        var healer = Put(game, game.Alice, "Kitsune Healer");
        var (legend, bears, giant) = (Put(game, game.Bob, "Isamaru, Hound of Konda"), Put(game, game.Bob, "Grizzly Bears"), Put(game, foe, "Hill Giant"));
        Assert.Equal<object>([legend], Legal(game, ((ActivatedAbilityDef)Shield(healer).Definition!).Targets, healer));
        Assert.True(await game.ActivateAsync(game.Alice, Shield(healer), legend));
        await game.ResolveAsync();
        using (game.Game.EnterScope())
        {
            Assert.Equal(0, DamageFunnel.Deal(legend, 1, giant, combat: true));
            Assert.Equal(0, DamageFunnel.Deal(legend, 1, giant));
            Assert.Equal(1, DamageFunnel.Deal(giant, 1, legend));
        }

        healer.Untap();
        var next = Assert.Single(healer.Abilities.OfType<ActivatedAbility>(), ability => !ReferenceEquals(ability, Shield(healer)));
        Assert.True(await game.ActivateAsync(game.Alice, next, bears));
        await game.ResolveAsync();
        using var scope = game.Game.EnterScope();
        Assert.Equal(0, DamageFunnel.Deal(bears, 1, giant));
        Assert.Equal(1, DamageFunnel.Deal(bears, 1, giant));
    }

    /// <summary>The words of Encircling Fissure, the one card that names its group by a targeted opponent.</summary>
    [Fact]
    public async Task TheCreaturesATargetedOpponentControls()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var (bob, dave) = (game.Bob, game.Players[^1]);
        var (theirs, others) = (Put(game, dave, "Hill Giant"), Put(game, bob, "Hill Giant"));
        const string line = "Prevent all combat damage that would be dealt this turn by creatures target opponent controls.";
        var fixture = Majik.Core.CardText.DefinitionGenerator.GenerateReplacing(
            new Majik.Core.CardData.CardEntity { Name = "Fissure fixture", ManaCost = "{W}", TypeLine = "Instant", OracleText = line, Layout = "normal", ColorIdentity = "W", Colors = "W" });
        Assert.True(fixture.Card is not null, string.Join("; ", fixture.Refusals));
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(fixture.Card.Definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        Assert.True(await game.CastAsync(game.Alice, card, dave));
        await game.ResolveAsync();
        using var scope = game.Game.EnterScope();
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, theirs, combat: true));
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, theirs));
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, others, combat: true));
        theirs.ChangeController(bob);
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, theirs, combat: true));
    }

    /// <summary>Words close to these cards' that say something else are refused, not read as the whole.</summary>
    [Theory]
    [InlineData("Prevent all combat damage that would be dealt this combat.")]
    [InlineData("Prevent half the damage that would be dealt this turn.")]
    [InlineData("Prevent all but 1 damage that would be dealt to target creature this turn.")]
    [InlineData("Prevent all excess damage that would be dealt this turn.")]
    [InlineData("Prevent all damage that would be dealt to you until your next turn.")]
    [InlineData("Prevent all combat damage that would be dealt this turn by creatures with banding.")]
    [InlineData("Prevent all combat damage that would be dealt by creatures that entered this turn.")]
    [InlineData("Prevent all damage that would be dealt to target player's creatures this turn.")]
    [InlineData("Prevent all combat damage that would be dealt this turn by creatures the monarch controls.")]
    [InlineData("Prevent all damage that would be dealt this turn by the source of target ability.")]
    [InlineData("Prevent all combat damage that would be dealt to and dealt by this turn.")]
    [InlineData("Prevent all combat damage.")]
    public void ANearMissIsRefused(string line) =>
        Assert.Null(Majik.Core.CardText.DefinitionGenerator.GenerateReplacing(new Majik.Core.CardData.CardEntity
            { Name = "Near miss", ManaCost = "{W}", TypeLine = "Instant", OracleText = line, Layout = "normal", ColorIdentity = "W", Colors = "W" }).Card);
}
