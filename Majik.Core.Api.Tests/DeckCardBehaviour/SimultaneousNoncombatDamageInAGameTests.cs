using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #6331 — noncombat damage one spell deals to several recipients is one event (CR 120.4): every replacement and
/// prevention effect is applied and every question answered before any damage is dealt, then all of it is dealt, then
/// triggers and state-based actions see it (CR 603.2, 704.4).
/// </summary>
public sealed class SimultaneousNoncombatDamageInAGameTests
{
    private const int Seed = 6331;

    private static async Task CastAsync(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, spell, targets));
    }

    private static Permanent Wall(TestGame game, Player player) => (Permanent)game.Place(player, "Wall of Stone");

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [Validates("Chandra's Ignition", 1)]
    public async Task Ignition_UsesTheTargetsPowerOnResolutionAndDealsTheDamageTogether(bool fourSeats, bool animatedSource)
    {
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        var source = (Permanent)game.Place(game.Alice, animatedSource ? "Azorius Keyrune" : "Grizzly Bears");
        if (animatedSource)
        {
            Assert.False(source.IsEffectivelyCreature());
            var animation = Assert.Single(source.Abilities.OfType<IActivatedAbility>(), ability => ability is not IManaAbility);
            game.AddMana(game.Alice, "{W}{U}");
            Assert.True(await game.ActivateAsync(game.Alice, animation));
            await game.ResolveAsync();
            Assert.True(source.IsEffectivelyCreature());
        }
        var creatures = game.Players.Select(player => Wall(game, player)).ToArray();
        var opponents = game.Players.Where(player => player != game.Alice).ToArray();
        var artifact = game.Place(game.Bob, "Mind Stone");
        var damage = game.Record<DamageDealtEvent>();
        var seen = new List<(int[] Marked, int[] Life)>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(entry =>
        {
            if (entry.SourceCard == source)
                seen.Add(([.. creatures.Select(card => card.MarkedDamage)], [.. opponents.Select(player => player.LifeTotal)]));
        });

        await CastAsync(game, game.Alice, "Chandra's Ignition", "{3}{R}{R}", source);
        await CastAsync(game, game.Alice, "Giant Growth", "{G}", source);
        await game.ResolveAsync();

        Assert.Equal(creatures.Length + opponents.Length, damage.Count);
        Assert.All(damage, entry =>
        {
            Assert.Same(source, entry.SourceCard);
            Assert.Equal(5, entry.Amount);
            Assert.NotEqual(DamageType.Combat, entry.DamageType);
        });
        Assert.Equal(damage.Count, seen.Count);
        Assert.All(seen, observation =>
        {
            Assert.All(observation.Marked, marked => Assert.Equal(5, marked));
            Assert.All(observation.Life, life => Assert.Equal(15, life));
        });
        Assert.All(creatures, creature => Assert.Equal(ZoneType.Battlefield, creature.Zone));
        Assert.DoesNotContain(damage, entry => entry.TargetCard == artifact || entry.TargetCard == source);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Ignition_DealsNoDamageWhenItsTargetLeavesOrChangesControl(bool changesControl)
    {
        using var game = new TestGame();
        var source = (Creature)game.Place(game.Alice, "Grizzly Bears");
        Wall(game, game.Bob);
        var damage = game.Record<DamageDealtEvent>();
        var countered = game.Record<SpellCounteredEvent>();
        await CastAsync(game, game.Alice, "Chandra's Ignition", "{3}{R}{R}", source);
        if (changesControl)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
            Assert.Same(game.Bob, source.Controller);
        }
        else
        {
            await CastAsync(game, game.Bob, "Unsummon", "{U}", source);
        }
        await game.ResolveAsync();

        Assert.Empty(damage);
        Assert.Equal(SpellCounterReason.AllTargetsIllegal, Assert.Single(countered).Reason);
    }

    // ── One lifelink source, one gain (CR 119.9, 702.15b) ───────────────

    [Fact]
    [Validates("Chandra's Ignition", 1)]
    public async Task ALifelinkDeathtouchSource_HittingCreaturesAndOpponents_GainsOnce()
    {
        using var game = new TestGame(carol: new());
        var nighthawk = (Permanent)game.Place(game.Alice, "Vampire Nighthawk");
        var others = new[] { Wall(game, game.Alice), Wall(game, game.Bob), Wall(game, game.Carol) };
        var life = game.Record<LifeChangedEvent>();
        await CastAsync(game, game.Alice, "Chandra's Ignition", "{3}{R}{R}", nighthawk);
        await game.ResolveAsync();

        // 2 damage to each of three walls and two opponents, one gain of 10.
        var gain = Assert.Single(life, e => ReferenceEquals(e.Player, game.Alice));
        Assert.Equal(10, gain.NewLife - gain.PreviousLife);
        Assert.Equal(30, game.Alice.LifeTotal);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(18, game.Carol.LifeTotal);
        Assert.All(others, wall => Assert.Equal(ZoneType.Graveyard, wall.Zone)); // CR 702.2b, 704.5h
        Assert.Equal(ZoneType.Battlefield, nighthawk.Zone);
    }

    [Fact]
    public async Task ALifelinkSourcesGroupDamage_IsOneLifeGainingEventForItsTriggers()
    {
        using var game = new TestGame(carol: new());
        var hawk = (Permanent)game.Place(game.Alice, "Healer's Hawk");
        var pridemate = (Permanent)game.Place(game.Alice, "Ajani's Pridemate");
        Wall(game, game.Bob);
        await CastAsync(game, game.Alice, "Chandra's Ignition", "{3}{R}{R}", hawk);
        await game.ResolveAsync();

        Assert.Equal(24, game.Alice.LifeTotal);
        Assert.Equal(1, pridemate.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // ── Triggers and recipients see all of it (CR 120.4, 603.2) ─────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LinkedDamageAffectsBothTargetsBeforePublishingEitherHit(bool fourSeats)
    {
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var wall = Wall(game, game.Bob);
        var seen = new List<(int, int)>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ => seen.Add((game.Bob.LifeTotal, wall.MarkedDamage)));

        await CastAsync(game, game.Alice, "Searing Blaze", "{R}{R}", game.Bob, wall);
        await game.ResolveAsync();

        Assert.Equal([(19, 1), (19, 1)], seen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LinkedCreatureUsesTheWalkersControllerWhenTheWalkerLeavesOrPhasesOut(bool phasesOut)
    {
        using var game = new TestGame();
        var walker = (Permanent)await game.EnterAsync(game.Alice, "Karn Liberated");
        var wall = Wall(game, game.Bob);
        using (game.Game.EnterScope())
            game.Services.Effects.Register(ControlEffects.Gain(walker, game.Bob));
        await CastAsync(game, game.Alice, "Searing Blaze", "{R}{R}", walker, wall);
        if (phasesOut) await CastAsync(game, game.Bob, "Clever Concealment", "{2}{W}{W}", walker);
        else await CastAsync(game, game.Alice, "Beast Within", "{2}{G}", walker);
        await game.ResolveAsync();

        Assert.False(walker.IsPresentOnBattlefield);
        Assert.Equal(phasesOut ? ZoneType.Battlefield : ZoneType.Graveyard, walker.Zone);
        Assert.Equal(1, wall.MarkedDamage);
    }

    [Fact]
    public async Task LinkedCreatureBecomesIllegalWhenThePlaneswalkerChangesController()
    {
        using var game = new TestGame();
        var walker = (Permanent)await game.EnterAsync(game.Bob, "Karn Liberated");
        var wall = Wall(game, game.Bob);
        var loyalty = walker.GetEffectiveLoyalty();
        await CastAsync(game, game.Alice, "Searing Blaze", "{R}{R}", walker, wall);
        using (game.Game.EnterScope())
            game.Services.Effects.Register(ControlEffects.Gain(walker, game.Alice));
        await game.ResolveAsync();

        Assert.Equal(loyalty - 1, walker.GetEffectiveLoyalty());
        Assert.Equal(0, wall.MarkedDamage);
    }

    [Fact]
    public async Task LinkedCreaturePhasingOutDoesNotStopDamageToThePlayer()
    {
        using var game = new TestGame();
        var wall = Wall(game, game.Bob);
        await CastAsync(game, game.Alice, "Searing Blaze", "{R}{R}", game.Bob, wall);
        await CastAsync(game, game.Bob, "Clever Concealment", "{2}{W}{W}", wall);
        await game.ResolveAsync();

        Assert.False(wall.IsPresentOnBattlefield);
        Assert.Equal(0, wall.MarkedDamage);
        Assert.Equal(19, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task AtTheFirstDamageEvent_EveryCreatureHasBeenDealtItsDamage()
    {
        using var game = new TestGame(carol: new());
        var walls = new[] { Wall(game, game.Alice), Wall(game, game.Bob), Wall(game, game.Carol) };
        var seen = new List<int[]>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ => seen.Add([.. walls.Select(w => w.MarkedDamage)]));
        await CastAsync(game, game.Alice, "Pyroclasm", "{1}{R}");
        await game.ResolveAsync();

        Assert.Equal(3, seen.Count);
        Assert.All(seen, marked => Assert.Equal([2, 2, 2], marked));
    }

    [Fact]
    public async Task AtTheFirstDamageEvent_EveryPlayerHasLostItsLife_AndAPlayerWhoLeftIsDealtNone()
    {
        using var game = new TestGame(carol: new(), dave: new TestSeat(Life: 0));
        game.CheckStateBasedActions();
        var dave = game.Players.Single(p => p.Name == "Dave");
        Assert.True(dave.HasLost);
        var seen = new List<int[]>();
        var hit = new List<Player?>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(e =>
        {
            hit.Add(e.TargetPlayer);
            seen.Add([game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal]);
        });
        await CastAsync(game, game.Alice, "Flame Rift", "{1}{R}");
        await game.ResolveAsync();

        Assert.Equal([game.Alice, game.Bob, game.Carol], hit);
        Assert.All(seen, lives => Assert.Equal([16, 16, 16], lives));
    }

    [Fact]
    public async Task DividedDamage_ToACreatureAPlaneswalkerAndAPlayer_IsOneEvent()
    {
        using var game = new TestGame();
        var wall = Wall(game, game.Bob);
        var karn = (Permanent)await game.EnterAsync(game.Bob, "Karn Liberated");
        var loyalty = karn.Counters.Count(CounterType.Loyalty);
        var seen = new List<(int, int, int)>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ =>
            seen.Add((wall.MarkedDamage, karn.Counters.Count(CounterType.Loyalty), game.Bob.LifeTotal)));
        var spell = game.Place(game.Alice, "Arc Lightning", ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{R}");
        game.Script(game.Alice).QueueTargets([wall, karn, game.Bob]);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(3, seen.Count);
        Assert.All(seen, state => Assert.Equal((1, loyalty - 1, 19), state));
    }

    [Fact]
    public async Task EachCreatureAndEachPlaneswalker_AreDealtTheirDamageTogether()
    {
        using var game = new TestGame(carol: new());
        var wall = Wall(game, game.Alice);
        var karn = (Permanent)await game.EnterAsync(game.Carol, "Karn Liberated");
        var loyalty = karn.Counters.Count(CounterType.Loyalty);
        var seen = new List<(int, int)>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ =>
            seen.Add((wall.MarkedDamage, karn.Counters.Count(CounterType.Loyalty))));
        await CastAsync(game, game.Alice, "Storm's Wrath", "{2}{R}{R}");
        await game.ResolveAsync();

        Assert.Equal(2, seen.Count);
        Assert.All(seen, state => Assert.Equal((4, loyalty - 4), state));
    }

    // ── What one recipient replaces does not depend on another's damage ──

    [Fact]
    public async Task ReplacementsAreAppliedToEveryRecipient_BeforeAnyDamageIsDealt()
    {
        using var game = new TestGame();
        var first = Wall(game, game.Alice);
        var second = Wall(game, game.Bob);
        // "Prevent all damage to the second wall while the first has no damage."
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetCreature, second) && first.MarkedDamage == 0,
            (_, _) => null));
        await CastAsync(game, game.Alice, "Pyroclasm", "{1}{R}");
        await game.ResolveAsync();

        Assert.Equal(2, first.MarkedDamage);
        Assert.Equal(0, second.MarkedDamage);
    }

    [Fact]
    public async Task APreventionOrARedirectionOfOneRecipient_DoesNotChangeTheOthers()
    {
        using var game = new TestGame(carol: new());
        var mine = Wall(game, game.Alice);
        var shielded = Wall(game, game.Bob);
        var redirected = Wall(game, game.Carol);
        var shield = new PreventNextNDamageToCreatureShield(shielded, 1);
        game.Services.Replacements.Register(shield);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetCreature, redirected),
            (intent, _) => intent with { TargetCreature = shielded }));
        var hits = game.Record<DamageDealtEvent>();
        await CastAsync(game, game.Alice, "Pyroclasm", "{1}{R}");
        await game.ResolveAsync();

        // CR 614.9, 615.7: the shield takes 1 of the first damage to its creature only.
        Assert.Equal(2, mine.MarkedDamage);
        Assert.Equal(3, shielded.MarkedDamage);
        Assert.Equal(0, redirected.MarkedDamage);
        Assert.Equal(0, shield.RemainingPool);
        Assert.Equal([2, 1, 2], hits.Select(h => h.Amount));
    }

    [Fact]
    public async Task ACreatureAlreadyDealtLethalDamage_IsStillDealtItsShare_AndDiesOnce()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var wall = Wall(game, game.Alice);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetCreature, wall),
            (intent, _) => intent with { TargetCreature = bears }));
        var hits = game.Record<DamageDealtEvent>();
        var moves = game.Record<Majik.Core.Events.CardMovedEvent>();
        await CastAsync(game, game.Alice, "Pyroclasm", "{1}{R}");
        await game.ResolveAsync();

        Assert.Equal([2, 2], hits.Select(h => h.Amount));
        Assert.All(hits, h => Assert.Same(bears, h.TargetCard));
        Assert.Single(moves, m => ReferenceEquals(m.Card, bears) && m.ToZone == ZoneType.Graveyard);
    }

    // CR 120.4b, 614.1a: a "can't be reduced below 1" effect sees all the damage the player is dealt at once.
    [Fact]
    public async Task Worship_SeesTheWholeOfTheDamageDealtToItsController()
    {
        using var game = new TestGame(bob: new TestSeat(Life: 3));
        game.Place(game.Bob, "Worship");
        var wall = Wall(game, game.Bob);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetCreature, wall),
            (intent, _) => intent with { TargetCreature = null, TargetPlayer = game.Bob }));
        var spell = game.Place(game.Alice, "Earthquake", ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{R}");
        game.Script(game.Alice).QueueX(2);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(1, game.Bob.LifeTotal);
        Assert.False(game.Bob.HasLost);
    }

    // CR 614.6: Soul-Scar Mage's counters are what is dealt instead, and ordering it against a doubler adds none while asked.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task SoulScarMagesCounters_AreAddedOnce_AfterTheOrderIsChosen(int choice)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Soul-Scar Mage");
        game.Place(game.Alice, "Furnace of Rath");
        var wall = Wall(game, game.Bob);
        var during = -1;
        await CastAsync(game, game.Alice, "Pyroclasm", "{1}{R}");
        game.SetAgent(game.Bob, new Ordering(_ =>
        {
            during = wall.Counters.Count(CounterType.MinusOneMinusOne);
            return Task.FromResult(choice);
        }));
        await game.ResolveAsync();

        Assert.Equal(0, during);
        // The orders are offered Soul-Scar Mage first (two counters), then Furnace of Rath first (four).
        Assert.Equal(choice == 0 ? 2 : 4, wall.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(0, wall.MarkedDamage);
    }

    // CR 615.5: what a prevention effect does besides preventing happens after the whole damage event.
    [Fact]
    public async Task DeflectingPalmsDamage_IsDealtAfterTheWholeOfTheEventItPrevented()
    {
        using var game = new TestGame(carol: new());
        await CastAsync(game, game.Alice, "Flame Rift", "{1}{R}");
        await CastAsync(game, game.Bob, "Deflecting Palm", "{R}{W}");
        var hits = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();

        Assert.Equal([game.Alice, game.Carol, game.Alice], hits.Select(h => h.TargetPlayer));
        Assert.Equal(12, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(16, game.Carol.LifeTotal);
    }

    // ── What the entry returns (CR 120.4c, 702.15b) ──────────────────────

    [Fact]
    public async Task TheEntry_ReturnsWhatEachRecipientWasDealt_AndEachLifelinkSourceGainsOnItsOwn()
    {
        using var game = new TestGame(carol: new());
        var hawk = game.Place(game.Alice, "Healer's Hawk");
        var nighthawk = game.Place(game.Alice, "Vampire Nighthawk");
        var wall = Wall(game, game.Bob);
        game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(wall, 5));
        game.Place(game.Alice, "Furnace of Rath");
        game.SetAgent(game.Bob, new Ordering(_ => Task.FromResult(0)));
        var gains = game.Record<LifeChangedEvent>();
        using var scope = game.Game.EnterScope();

        var dealt = await DamageFunnel.DealTogetherAsync(
            [
                new(game.Carol, 1, hawk), new(wall, 1, hawk), new(game.Bob, 2, nighthawk), new(game.Carol, 0, nighthawk),
                new(game.Carol, 2, nighthawk),
            ],
            ResolutionContext.For(game.Alice, null, game.Context(), null));

        // Doubled, the wall's 2 all prevented; an entry of no damage is dealt none.
        Assert.Equal([2, 0, 4, 0, 4], dealt.Select(d => d.Amount));
        Assert.Equal([game.Carol, null, game.Bob, null, game.Carol], dealt.Select(d => d.Recipient));
        Assert.Equal([2, 8], gains.Where(g => g.Player == game.Alice).Select(g => g.NewLife - g.PreviousLife).Order());
        Assert.Equal(14, game.Carol.LifeTotal);
        Assert.Equal(16, game.Bob.LifeTotal);
    }

    // ── Questions are asked before any damage is dealt (CR 101.4, 616.1) ─

    [Fact]
    public async Task WhileTheOrderIsAsked_NothingHasBeenDealt_AndSeatsAreAskedInApnapOrder()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Furnace of Rath");
        var walls = new[] { Wall(game, game.Alice), Wall(game, game.Bob), Wall(game, game.Carol) };
        foreach (var wall in walls.Skip(1))
            game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(wall, 1));
        var hits = game.Record<DamageDealtEvent>();
        var asked = new List<Player>();
        await CastAsync(game, game.Alice, "Pyroclasm", "{1}{R}");
        foreach (var player in new[] { game.Bob, game.Carol })
        {
            game.SetAgent(player, new Ordering(_ =>
            {
                asked.Add(player);
                Assert.Empty(hits);
                Assert.All(walls, w => Assert.Equal(0, w.MarkedDamage));
                return Task.FromResult(0);
            }));
        }
        await game.ResolveAsync();

        Assert.Equal([game.Bob, game.Carol], asked);
        Assert.Equal(3, hits.Count);
        Assert.Equal(4, walls[0].MarkedDamage);
    }

    [Fact]
    public async Task ASeatThatConcedesWhileAsked_IsDealtNothing_AndTheRestAreDealtOnce()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Pyroclasm"], Battlefield: ["Mountain", "Mountain", "Furnace of Rath", "Wall of Stone"]),
            new Seat(Battlefield: ["Wall of Stone"]), new Seat(Battlefield: ["Wall of Stone"]));
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Pyroclasm");
        var mine = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Wall of Stone");
        var bobs = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Wall of Stone");
        var carols = (Permanent)table.In(table.Carol, ZoneType.Battlefield, "Wall of Stone");
        facade.Game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(carols, 1));
        var hits = new List<DamageDealtEvent>();
        facade.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
        Task? departure = null;
        var dealtWhileAsked = -1;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || prompt.ModeOptions is null) return false;
            dealtWhileAsked = hits.Count;
            departure = facade.ConcedeAsync(table.Carol.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure!;
        Assert.Equal(0, dealtWhileAsked);
        Assert.Equal([(mine, 4), (bobs, 4)], hits.Select(h => ((Permanent)h.TargetCard!, h.Amount)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task LinkedDamageRespectsDeparturesDuringReplacementOrdering(int departingSeat)
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Searing Blaze"], Battlefield: ["Mountain", "Mountain", "Furnace of Rath"]),
            new Seat(Battlefield: ["Wall of Stone"]), new Seat(), new Seat());
        using var game = table.Facade;
        var wall = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Wall of Stone");
        var blaze = table.In(table.Alice, ZoneType.Hand, "Searing Blaze");
        game.Game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(wall, 1));
        table.TargetOrder.Enqueue(table.Bob.Id);
        table.TargetOrder.Enqueue(wall.InstanceId);
        var hits = new List<DamageDealtEvent>();
        game.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || prompt.ModeOptions is null) return false;
            Assert.Empty(hits);
            departure = game.ConcedeAsync(game.Seats[departingSeat].Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(blaze))).WaitAsync(HangGuard.Bound);
        await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        if (departingSeat == 2)
            Assert.Equal(2, Assert.Single(hits, hit => hit.TargetPlayer == table.Bob).Amount);
        else
            Assert.Empty(hits);
    }

    [Theory]
    [InlineData("Pyroclasm", 2)]
    [InlineData("Searing Blaze", 2)]
    [InlineData("Searing Blaze", 4)]
    public async Task SavingAtTheReplacementQuestion_ResumesTheWholeEventExactlyOnce(string name, int seats)
    {
        GameFacade Position()
        {
            // Bob orders Furnace against Soul-Scar Mage for the damage to the Wall.
            var caster = new Seat(Hand: [name], Battlefield: ["Mountain", "Mountain", "Furnace of Rath", "Soul-Scar Mage"]);
            var recipient = new Seat(Battlefield: ["Wall of Stone"]);
            return (seats == 4 ? LiveTable.Create(caster, recipient, new Seat(), new Seat()) : LiveTable.Create(caster, recipient)).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var spell = live.Alice.Zones.Hand.GetCards().Single();
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        PromptDto prompt;
        while (true)
        {
            var next = Next(prompts);
            Assert.Same(next, await Task.WhenAny(next, live.FullGameTask!));
            prompt = await next;
            if (prompt.ModeOptions is not null) break;
            GameCommand command = prompt.TargetsView is not null
                ? new ChooseTargetsCommand(prompt.PlayerCandidates?.Any(candidate => candidate.Id == live.Bob.Id) == true
                    ? [live.Bob.Id] : [Wall(live).InstanceId])
                : prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)) ? new DeclareAttackersCommand([])
                : SnapshotReplayTests.NextCommand(live, prompt);
            await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        Assert.Equal(live.Bob.Id, prompt.PlayerId);
        Assert.Equal(0, Wall(live).MarkedDamage);
        Assert.Equal(0, Wall(live).Counters.Count(CounterType.MinusOneMinusOne));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts); } while (restored.ModeOptions is null);
        Assert.Equal(prompt.ModeOptions, restored.ModeOptions);
        List<(Guid Recipient, int Amount)>? expected = null;
        foreach (var (game, queue) in new[] { (live, prompts), (replay, replayPrompts) })
        {
            var hits = new List<DamageDealtEvent>();
            game.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
            await game.SubmitAsync(new ChooseModeCommand(0) { PlayerId = game.Bob.Id }).WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), (await Next(queue)).ExpectedKinds);
            var hit = Assert.Single(hits);
            if (name == "Searing Blaze")
            {
                Assert.Same(game.Bob, hit.TargetPlayer);
                Assert.Equal(2, hit.Amount);
                Assert.Contains(Wall(game).Counters.Count(CounterType.MinusOneMinusOne), new[] { 1, 2 });
            }
            else
            {
                Assert.Equal("Soul-Scar Mage", hit.TargetCard!.Name);
                Assert.Contains(Wall(game).Counters.Count(CounterType.MinusOneMinusOne), new[] { 2, 4 });
            }
            List<(Guid, int)> actual = [(hit.TargetInstanceId, hit.Amount)];
            if (expected is null) expected = actual;
            else Assert.Equal(expected, actual);
        }
        Assert.Equal(Fingerprint(live.Game), Fingerprint(replay.Game));

        static Permanent Wall(GameFacade game) =>
            (Permanent)game.Bob.Zones.Battlefield.GetCards().Single(c => c.Name == "Wall of Stone");
        static Task<PromptDto> Next(Channel<PromptDto> queue) =>
            queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    [Fact]
    public async Task ASweepOfAnEmptyBoard_DealsNothingAndAsksNobody()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Furnace of Rath");
        var hits = game.Record<DamageDealtEvent>();
        await CastAsync(game, game.Alice, "Pyroclasm", "{1}{R}");
        await game.ResolveAsync();

        Assert.Empty(hits);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    private sealed class Ordering(Func<IReadOnlyList<string>, Task<int>> answer) : StubAgent, IPlayerAgent
    {
        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext context, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);
        public Task<int> ChooseReplacementOrderAsync(GameContext context, IReadOnlyList<string> orders, CancellationToken ct) =>
            answer(orders);
    }
}
