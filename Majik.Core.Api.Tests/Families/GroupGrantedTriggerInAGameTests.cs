using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A static ability that gives a quoted triggered ability to a group or an attached permanent (CR 611.3a, 613.1f): each
/// affected permanent has its own trigger, controlled by the controller of that permanent (CR 113.8, 603.3a).
/// </summary>
public sealed class GroupGrantedTriggerInAGameTests
{
    private static TriggeredAbilityDef AttackDraw() => new(
        new TriggerDef.AttacksSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)));

    private static CardDefinition Granter(string name, Selector affected, params AbilityDef[] given) =>
        CardDefinition.Creature(name, "{2}{R}", 1, 1)
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(affected,
                [new LayerPart.Abilities(new AbilityChange.AddAbilities([.. given]))])))
            .Build();

    private static CardDefinition OtherCreaturesDraw(string name = "Fixture Warcaller") =>
        Granter(name, Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other), AttackDraw());

    private static Permanent Built(LiveTable table, Player player, CardDefinition definition)
    {
        var card = (Permanent)DefinitionBuild.Build(definition, player);
        table.PlaceBuilt(player, card);
        return card;
    }

    private static Permanent Find(LiveTable table, Player player, string name) =>
        (Permanent)table.In(player, ZoneType.Battlefield, name);

    // Each active seat attacks the next seat with its own named creature.
    private static void AttackWith(LiveTable table, params (Player Seat, Permanent Attacker)[] attackers) =>
        table.AttackAnswer = p =>
        {
            var seats = table.Facade.Seats.ToList();
            var seat = seats.Single(s => s.Id == p.PlayerId);
            var defender = seats[(seats.IndexOf(seat) + 1) % seats.Count];
            return new DeclareAttackersCommand(attackers.Where(a => ReferenceEquals(a.Seat, seat))
                .Select(a => new AttackerDeclarationDto(a.Attacker.InstanceId, defender.Id)).ToArray());
        };

    private static List<(Permanent Source, Player Controller)> Firings(LiveTable table)
    {
        var firings = new List<(Permanent, Player)>();
        table.Facade.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability.Source is Permanent source) firings.Add((source, e.Ability.Controller));
        });
        return firings;
    }

    [Fact]
    public async Task EachAttackersControllerDrawsNotTheGrantersController()
    {
        var table = LiveTable.Create(new Seat(), new Seat(Battlefield: ["Memnite"]),
            new Seat(Battlefield: ["Memnite"]), new Seat(Battlefield: ["Memnite"]));
        using var facade = table.Facade;
        var granter = Built(table, table.Alice, OtherCreaturesDraw());
        var seats = facade.Seats;
        var bearers = seats.Skip(1).Select(s => Find(table, s, "Memnite")).ToList();
        AttackWith(table, [(table.Alice, granter), .. seats.Skip(1).Zip(bearers)]);
        var firings = Firings(table);

        await table.RunAsync(_ => null, maxTurns: 4);

        Assert.Empty(table.Problems);
        Assert.Equal(bearers.Zip(seats.Skip(1)), firings);
    }

    // CR 613.7a: a static ability's effect has its source's timestamp, so the source says which of the two is later.
    private static DefinedStaticEffect LoseAll(Selector affected, Permanent source) =>
        new(ContinuousEffectDef.Of(affected, new LayerPart.Abilities(AbilityChange.RemoveAll)), Layer.Abilities, source);

    private static readonly Selector Memnites = Selector.Permanents(ObjectFilter.Is(CardSubtype.Construct));
    private static readonly Selector Granters = Selector.Permanents(ObjectFilter.Is(CardType.Creature) & new ObjectFilter.Not(ObjectFilter.Is(CardSubtype.Construct)));

    // Alice has the granter, a Memnite and an Ingot; the Memnite attacks Bob. Arrange runs at the beginning of combat,
    // and Respond once the trigger is on the stack.
    private static async Task<(LiveTable Table, Permanent Granter, Permanent Bearer, List<(Permanent Source, Player Controller)> Firings,
        List<Player> Draws)> Attack(Action<LiveTable, Permanent, Permanent>? arrange = null,
        Action<LiveTable, Permanent, Permanent>? respond = null, bool granterEnters = false, params string[] also)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Memnite", "Darksteel Ingot", .. also]), new Seat());
        var bearer = Find(table, table.Alice, "Memnite");
        Permanent granter;
        if (granterEnters)
        {
            granter = (Permanent)DefinitionBuild.Build(OtherCreaturesDraw(), table.Alice);
            table.Facade.Game.Place(table.Alice, (Card)granter, ZoneType.Hand);
        }
        else granter = Built(table, table.Alice, OtherCreaturesDraw());
        table.Attack.Add(bearer.InstanceId);
        var firings = Firings(table);
        var draws = new List<Player>();
        table.Facade.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (table.Facade.CurrentPhase != StepStateType.PreCombatMain) draws.Add(e.Player);
        });
        var answered = false;
        var atCombat = table.InStep(StepStateType.BeginningOfCombat, () =>
        {
            arrange?.Invoke(table, granter, bearer);
            return null;
        });
        await table.RunAsync(p =>
        {
            if (respond is not null && !answered && firings.Count > 0 && table.StackCount > 0)
            {
                answered = true;
                respond(table, granter, bearer);
            }
            return atCombat(p);
        }, maxTurns: 1);
        Assert.Empty(table.Problems);
        return (table, granter, bearer, firings, draws);
    }

    // With <paramref name="later"/>, the silencing source enters now, after the granter; otherwise it is the Ingot, which
    // was there first.
    private static void Silence(LiveTable table, Selector affected, bool later = true)
    {
        var source = later
            ? Built(table, table.Alice, CardDefinition.Artifact("Fixture Silencer", "{1}").Build())
            : (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Darksteel Ingot");
        table.Facade.Game.Services.Effects.Register(LoseAll(affected, source));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task EachGranterGivesItsOwnTrigger(bool oneLeaves, int expected)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Memnite"]), new Seat());
        using var facade = table.Facade;
        var first = Built(table, table.Alice, OtherCreaturesDraw("Fixture First"));
        Built(table, table.Alice, OtherCreaturesDraw("Fixture Second"));
        var bearer = Find(table, table.Alice, "Memnite");
        table.Attack.Add(bearer.InstanceId);
        var firings = Firings(table);

        await table.RunAsync(table.InStep(StepStateType.BeginningOfCombat, () =>
        {
            if (oneLeaves) facade.Zones.MoveCardTo(first, ZoneType.Graveyard);
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Equal(Enumerable.Repeat((bearer, table.Alice), expected), firings);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task APermanentHasTheTriggerOnlyWhileItIsACreature(bool endsFirst, int expected)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Darksteel Ingot"]), new Seat());
        using var facade = table.Facade;
        Built(table, table.Alice, OtherCreaturesDraw());
        var ingot = Find(table, table.Alice, "Darksteel Ingot");
        var animation = new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)),
                new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
                new LayerPart.PtSet(PtFormula.Of(1, 1))),
            Layer.Type, ingot);
        var firings = Firings(table);
        var had = new List<bool>();
        if (!endsFirst) table.Attack.Add(ingot.InstanceId);

        await table.RunAsync(table.InMain(() =>
        {
            had.Add(ingot.Abilities.OfType<Majik.Core.Abilities.ITriggeredAbility>().Any());
            facade.Game.Services.Effects.Register(animation);
            had.Add(ingot.Abilities.OfType<Majik.Core.Abilities.ITriggeredAbility>().Any());
            if (endsFirst) facade.Game.Services.Effects.Unregister(animation);
            had.Add(ingot.Abilities.OfType<Majik.Core.Abilities.ITriggeredAbility>().Any());
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Equal([false, true, !endsFirst], had);
        Assert.Equal(expected, firings.Count);
    }

    [Theory]
    [InlineData("bearer-later", 0)]
    [InlineData("bearer-earlier", 1)]
    [InlineData("granter-later", 0)]
    [InlineData("granter-earlier", 0)]
    public async Task LosingAllAbilitiesFollowsTheTimestampOnTheBearerAndEndsTheGrantOnTheGranter(string lost, int expected)
    {
        var later = lost.EndsWith("-later", StringComparison.Ordinal);
        // With the older source, a bearer's grant is the later effect only if its granter enters after it.
        var enters = lost == "bearer-earlier";
        var (table, _, bearer, firings, draws) = await Attack(
            arrange: (t, granter, _) =>
            {
                Silence(t, lost.StartsWith("bearer", StringComparison.Ordinal) ? Memnites : Granters, later);
                if (enters) t.Facade.Zones.MoveCardTo(granter, ZoneType.Battlefield);
            },
            granterEnters: enters);
        using var facade = table.Facade;

        Assert.Equal(Enumerable.Repeat((bearer, table.Alice), expected), firings);
        Assert.Equal(expected, draws.Count);
    }

    [Theory]
    [InlineData("granter-leaves")]
    [InlineData("bearer-silenced")]
    [InlineData("bearer-stolen")]
    public async Task ATriggerOnTheStackResolvesForTheControllerItTriggeredFor(string response)
    {
        var (table, granter, bearer, firings, draws) = await Attack(respond: (t, source, memnite) =>
        {
            if (response == "granter-leaves") t.Facade.Zones.MoveCardTo(source, ZoneType.Graveyard);
            else if (response == "bearer-silenced") Silence(t, Memnites);
            else t.Facade.Game.Services.Effects.Register(ControlEffects.Gain(memnite, t.Bob));
        });
        using var facade = table.Facade;

        Assert.Equal([(bearer, table.Alice)], firings);
        Assert.Equal([table.Alice], draws);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyHasTheTriggerOnlyFromTheGrantAndACopyOfTheGranterGrantsIt(bool copyGranter)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Memnite", "Grizzly Bears"]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        using var facade = table.Facade;
        var granter = Built(table, table.Alice, Granter("Fixture Captain",
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.Other), AttackDraw()));
        var memnite = Find(table, table.Alice, "Memnite");
        var copy = Find(table, copyGranter ? table.Alice : table.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(facade.Game.Services.Effects, copy, copyGranter ? granter : memnite);
        table.Attack.Add(memnite.InstanceId);
        if (!copyGranter) table.BobAttacks.Add((copy.InstanceId, () => table.Alice.Id));
        var firings = Firings(table);

        await table.RunAsync(_ => null, maxTurns: copyGranter ? 1 : 2);

        Assert.Empty(table.Problems);
        Assert.Equal(Enumerable.Repeat((memnite, table.Alice), copyGranter ? 2 : 1), firings);
    }

    // CR 111.4, 613.1f: a token is a permanent like any other to the grant.
    [Fact]
    public async Task ATokenBearerHasTheTrigger()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Memnite"]), new Seat());
        using var facade = table.Facade;
        Built(table, table.Alice, OtherCreaturesDraw());
        var memnite = Find(table, table.Alice, "Memnite");
        var firings = Firings(table);
        Permanent? token = null;

        await table.RunAsync(table.InMain(() =>
        {
            token = Majik.Core.Tokens.TokenFactory.CreateCopies(memnite, table.Alice, 1, facade.Zones).Single();
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.NotNull(token);
        Assert.Single(token.Abilities.OfType<Majik.Core.Abilities.ITriggeredAbility>());
        Assert.Empty(firings);
    }

    [Theory]
    [InlineData("alone", 1)]
    [InlineData("together", 2)]
    public async Task AGrantedEntersTriggerSeesItsBearerArrive(string how, int expected)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Memnite"]), new Seat());
        using var facade = table.Facade;
        var granter = (Permanent)DefinitionBuild.Build(Granter("Fixture Herald",
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl),
            new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)))), table.Alice);
        facade.Game.Place(table.Alice, (Card)granter, ZoneType.Hand);
        var memnite = (Permanent)table.In(table.Alice, ZoneType.Hand, "Memnite");
        var firings = Firings(table);

        await table.RunAsync(table.InMain(() =>
        {
            facade.Zones.MoveCardsTo(how == "alone"
                ? [new(granter, ZoneType.Battlefield)]
                : [new(granter, ZoneType.Battlefield), new(memnite, ZoneType.Battlefield)]);
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Equal(expected, firings.Count);
    }

    [Theory]
    [InlineData("bearer", 1)]
    [InlineData("both", 1)]
    [InlineData("granter-first", 0)]
    public async Task AGrantedDiesTriggerLooksBack(string who, int expected)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Memnite"]), new Seat());
        using var facade = table.Facade;
        var granter = Built(table, table.Alice, Granter("Fixture Mourner",
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other),
            new TriggeredAbilityDef(new TriggerDef.DiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)))));
        var memnite = Find(table, table.Alice, "Memnite");
        var firings = Firings(table);

        await table.RunAsync(table.InMain(() =>
        {
            if (who == "granter-first") facade.Zones.MoveCardTo(granter, ZoneType.Graveyard);
            facade.Zones.MoveCardsTo(who == "both"
                ? [new(granter, ZoneType.Graveyard), new(memnite, ZoneType.Graveyard)]
                : [new(memnite, ZoneType.Graveyard)]);
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Equal(expected, firings.Count);
    }

    // CR 603.3a, 603.10a: the player who controlled the bearer as it died controls the trigger, not its owner.
    [Fact]
    public async Task AGrantedDiesTriggerBelongsToTheLastControllerOfTheBearer()
    {
        var table = LiveTable.Create(new Seat(), new Seat(Battlefield: ["Memnite"]), new Seat());
        using var facade = table.Facade;
        Built(table, table.Carol, Granter("Fixture Mourner",
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other),
            new TriggeredAbilityDef(new TriggerDef.DiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)))));
        var memnite = Find(table, table.Bob, "Memnite");
        facade.Game.Services.Effects.Register(ControlEffects.Gain(memnite, table.Alice));
        var firings = Firings(table);

        await table.RunAsync(table.InMain(() =>
        {
            facade.Zones.MoveCardTo(memnite, ZoneType.Graveyard);
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Same(table.Bob, memnite.Owner);
        Assert.Equal([(memnite, table.Alice)], firings);
    }

    // CR 611.3a: "you control" follows the granter. It changes sides after attackers are declared and before damage.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGranterThatChangesControllerBeforeDamageServesItsNewControllersCreatures(bool attackerGains)
    {
        const string adjutant = "Co-Option Adjutant";
        var table = LiveTable.Create(new Seat(Battlefield: attackerGains ? ["Memnite"] : ["Memnite", adjutant]),
            new Seat(Battlefield: attackerGains ? ["Memnite", adjutant] : ["Memnite"]));
        using var facade = table.Facade;
        var granter = Find(table, attackerGains ? table.Bob : table.Alice, adjutant);
        var mine = Find(table, table.Alice, "Memnite");
        var theirs = Find(table, table.Bob, "Memnite");
        table.Attack.Add(mine.InstanceId);
        var firings = Firings(table);

        await table.RunAsync(table.InStep(StepStateType.DeclareAttackers, () =>
        {
            facade.Game.Services.Effects.Register(ControlEffects.Gain(granter, attackerGains ? table.Alice : table.Bob));
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Equal(19, table.Bob.LifeTotal);
        Assert.Equal(attackerGains ? [(mine, table.Alice)] : [], firings);
        Assert.Equal(attackerGains ? 1 : 0, mine.Abilities.OfType<Majik.Core.Abilities.ITriggeredAbility>().Count());
        Assert.Equal(attackerGains ? 0 : 1, theirs.Abilities.OfType<Majik.Core.Abilities.ITriggeredAbility>().Count());
    }

    // CR 611.3a: a Sliver that enters later is in the group; a stolen one follows its controller's Sliver.
    [Fact]
    public async Task ALaterSliverHasTheTriggerOnlyWhileTheGrantersControllerControlsIt()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Metallic Sliver"], Battlefield: ["Capricious Sliver"]), new Seat());
        using var facade = table.Facade;
        var sliver = (Permanent)table.In(table.Alice, ZoneType.Hand, "Metallic Sliver");
        var had = new List<int>();
        void Note() => had.Add(sliver.Abilities.OfType<Majik.Core.Abilities.ITriggeredAbility>().Count());

        await table.RunAsync(table.InMain(() =>
        {
            var effects = facade.Game.Services.Effects;
            Note();
            facade.Zones.MoveCardTo(sliver, ZoneType.Battlefield);
            Note();
            var theft = ControlEffects.Gain(sliver, table.Bob);
            effects.Register(theft);
            Note();
            effects.Unregister(theft);
            Note();
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Equal([0, 1, 0, 1], had);
    }

    // CR 510.2, 603.2c: three Slivers hit at once; each of the three triggers grows its own bearer.
    [Fact]
    public async Task ThreeSliversThatHitTogetherEachGrow()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Tempered Sliver", "Metallic Sliver", "Metallic Sliver"]), new Seat());
        using var facade = table.Facade;
        var slivers = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().ToList();
        table.Attack.AddRange(slivers.Select(s => s.InstanceId));
        var firings = Firings(table);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(3, slivers.Count);
        Assert.Equal(16, table.Bob.LifeTotal);
        Assert.Equal(3, firings.Distinct().Count());
        Assert.All(slivers, s => Assert.Equal(1, s.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne)));
    }

    // CR 603.3a, 611.3a: a plain Sliver's hit exiles its controller's card, which that player can then play this turn.
    [Fact]
    public async Task ASliverThatHitsLetsItsControllerPlayTheExiledCard()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Capricious Sliver", "Metallic Sliver"],
            Library: ["Forest", "Forest", "Forest"]), new Seat());
        using var facade = table.Facade;
        table.Attack.Add(Find(table, table.Alice, "Metallic Sliver").InstanceId);
        ICard? exiled = null;

        await table.RunAsync(table.InStep(StepStateType.PostCombatMain, () =>
        {
            exiled = Assert.Single(table.Alice.Zones.Exile.GetCards());
            return new PlayLandCommand(exiled.InstanceId);
        }));

        Assert.Empty(table.Problems);
        Assert.NotNull(exiled);
        Assert.Contains(exiled, table.Alice.Zones.Battlefield.GetCards());
    }

    // CR 109.5, 301.5: the attached permanent has the trigger, and its controller, not the Equipment's, draws.
    [Fact]
    public async Task TheAttachedPermanentHasTheTriggerForItsOwnControllerWhileAttached()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Memnite"]), new Seat(Battlefield: ["Memnite"]));
        using var facade = table.Facade;
        var (mine, theirs) = (Find(table, table.Alice, "Memnite"), Find(table, table.Bob, "Memnite"));
        var equipment = Built(table, table.Bob, CardDefinition.Artifact("Fixture Banner", "{1}")
            .WithSubtype(CardSubtype.Equipment)
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,
                [new LayerPart.PtModify(PtFormula.Of(1, 1)), new LayerPart.Abilities(AbilityChange.Add(AttackDraw()))])))
            .Build());
        equipment.AttachTo(theirs);
        table.Attack.Add(mine.InstanceId);
        var firings = Firings(table);
        var had = new List<(int Mine, int Theirs)>();
        void Note() => had.Add((mine.Abilities.OfType<Majik.Core.Abilities.ITriggeredAbility>().Count(),
            theirs.Abilities.OfType<Majik.Core.Abilities.ITriggeredAbility>().Count()));

        await table.RunAsync(table.InMain(() =>
        {
            Note();
            equipment.AttachTo(mine);
            Note();
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Equal([(0, 1), (1, 0)], had);
        Assert.Equal([(mine, table.Alice)], firings);
        Assert.Equal(18, table.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForkKeepsItsOwnGrants(bool removeGranter)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Memnite"]), new Seat());
        using var facade = table.Facade;
        var granter = Built(table, table.Alice, OtherCreaturesDraw());
        var memnite = Find(table, table.Alice, "Memnite");
        table.Attack.Add(memnite.InstanceId);
        SandboxGame? fork = null;
        await table.RunAsync(table.InStep(StepStateType.BeginningOfCombat, () =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            fork = SandboxGame.From(facade.Seats, new GameRandom(1),
                p => p.Id == table.Alice.Id ? script : new ScriptedAgent { PlainAnswers = true });
            var bob = fork.State.PlayerFor(table.Bob);
            script.QueueAttackers(eligible => new CombatPlan([new(eligible.Single(c => c.Name == "Memnite"), bob)]));
            if (removeGranter)
                fork.Game.Services.Zones.MoveCardTo(fork.State.CardMap[granter.InstanceId], ZoneType.Graveyard);
            return null;
        }));
        Assert.Empty(table.Problems);
        Assert.NotNull(fork);
        var draws = new List<CardDrawnEvent>();
        fork.Bus.Subscribe<CardDrawnEvent>(draws.Add);

        await fork.ResumeAsync(PhaseStateType.Combat, fork.State.PlayerFor(table.Alice), 1, 1).WaitAsync(HangGuard.Bound);

        Assert.Equal(removeGranter ? 0 : 1, draws.Count);
        Assert.Equal(ZoneType.Battlefield, granter.Zone);
    }
}
