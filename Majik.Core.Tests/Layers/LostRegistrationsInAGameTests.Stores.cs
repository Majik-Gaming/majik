using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Layers;

public sealed partial class LostRegistrationsInAGameTests
{
    // ---- activated abilities (CR 602.5, 605.1a, 606.3)

    private static async Task<Permanent> EnterNamingAsync(TestGame game, string name, string? chosen)
    {
        if (chosen is not null) game.Script(game.Alice).QueueCardName(chosen);
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        return source;
    }

    // With a counter: it is a 0/0.
    private static Permanent PutBallista(TestGame game, Player player)
    {
        var ballista = Put(game, player, "Walking Ballista");
        using var scope = game.Game.EnterScope();
        ballista.Counters.Add(CounterType.PlusOnePlusOne, 1);
        return ballista;
    }

    // Bob's Walking Ballista ("Remove a +1/+1 counter: deals 1 damage") is asked to ping.
    private static async Task<bool> PingAsync(TestGame game, Permanent ballista)
    {
        using (game.Game.EnterScope()) ballista.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var ping = ballista.Abilities.OfType<IActivatedAbility>().Last();
        var activated = await game.ActivateAsync(game.Bob, ping, game.Alice);
        if (activated) await game.ResolveAsync();
        else game.Script(game.Bob).DiscardQueuedAnswers();
        return activated;
    }

    [Theory]
    [InlineData("Cursed Totem", null)]
    [InlineData("Pithing Needle", "Walking Ballista")]
    [InlineData("Sorcerous Spyglass", "Walking Ballista")]
    [InlineData("Phyrexian Revoker", "Walking Ballista")]
    public async Task AnActivationRestriction_IsGoneWhileItsSourceHasNoAbilities_AndComesBack(
        string name, string? chosen)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var source = await EnterNamingAsync(game, name, chosen);
        var ballista = PutBallista(game, game.Bob);
        Assert.False(await PingAsync(game, ballista), "it can't be activated");

        var lose = Lose(game, source);
        Assert.True(await PingAsync(game, ballista), "its restrictor has no abilities");

        End(game, lose);
        Assert.False(await PingAsync(game, ballista), "it has them back, naming the same card (CR 607.2)");
    }

    [Fact]
    public async Task BoundInGold_ThatLosesAllAbilities_LetsTheEnchantedCreaturesAbilityBeActivated()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var ballista = PutBallista(game, game.Bob);
        var gold = game.Place(game.Alice, "Bound in Gold", ZoneType.Hand);
        game.AddMana(game.Alice, "2W");
        Assert.True(await game.CastAsync(game.Alice, gold, ballista));
        await game.ResolveAsync();
        game.SetTurn(game.Bob);
        Assert.False(await PingAsync(game, ballista));

        var lose = Lose(game, (Permanent)gold);
        Assert.True(await PingAsync(game, ballista));

        End(game, lose);
        Assert.False(await PingAsync(game, ballista));
    }

    // Bob's mana source is asked to make mana.
    private static async Task<bool> TapForManaAsync(TestGame game, Permanent source)
    {
        if (source.IsTapped) source.Untap();
        var mana = source.Abilities.OfType<IManaAbility>().First();
        return await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(source, mana));
    }

    [Theory]
    [InlineData("Cursed Totem", "Llanowar Elves", null)]
    [InlineData("Stony Silence", "Sol Ring", null)]
    [InlineData("Collector Ouphe", "Sol Ring", null)]
    [InlineData("Karn, the Great Creator", "Sol Ring", null)]
    [InlineData("Phyrexian Revoker", "Llanowar Elves", "Llanowar Elves")]
    public async Task AManaAbilityRestriction_IsGoneWhileItsSourceHasNoAbilities(
        string name, string victim, string? chosen)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var source = await EnterNamingAsync(game, name, chosen);
        var rock = Put(game, game.Bob, victim);
        Assert.False(await TapForManaAsync(game, rock));

        var lose = Lose(game, source);
        Assert.True(await TapForManaAsync(game, rock));

        End(game, lose);
        Assert.False(await TapForManaAsync(game, rock));
    }

    [Fact]
    public async Task TheAbilitiesDampingMatrixStops_WorkWhileItHasNone()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var matrix = await EnterNamingAsync(game, "Damping Matrix", null);
        var ballista = PutBallista(game, game.Bob);
        Assert.False(await PingAsync(game, ballista));
        Lose(game, matrix);
        Assert.True(await PingAsync(game, ballista));
    }

    [Theory]
    [InlineData("Pithing Needle")]
    [InlineData("Karn, the Great Creator")]
    public async Task ALoyaltyRestriction_IsGoneWhileItsSourceHasNoAbilities(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = await EnterNamingAsync(game, name, name == "Pithing Needle" ? "Jace Beleren" : null);
        var walker = (Permanent)await game.EnterAsync(game.Bob, "Jace Beleren");
        await game.ResolveAsync();
        // Karn stops artifacts: Alice's Coating makes the opponent's planeswalker one.
        if (name != "Pithing Needle")
        {
            var coating = Put(game, game.Alice, "Liquimetal Coating");
            var coat = coating.Abilities.OfType<IActivatedAbility>().Single();
            Assert.True(await game.ActivateAsync(game.Alice, coat, walker));
            await game.ResolveAsync();
        }
        game.SetTurn(game.Bob);
        var ability = walker.Abilities.OfType<LoyaltyAbility>().First();
        bool Allowed()
        {
            using var scope = game.Game.EnterScope();
            return !Majik.Core.Rules.ActivatedAbilityRestrictions.IsLoyaltyAbilityRestricted(ability);
        }
        Assert.False(Allowed());

        var lose = Lose(game, source);
        Assert.True(Allowed());
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.ActivateLoyaltyAbility(ability, [])));

        End(game, lose);
        Assert.False(Allowed());
    }

    // ---- attack taxes (CR 508.1g-h)

    [Theory]
    [InlineData("Ghostly Prison")]
    [InlineData("Propaganda")]
    [InlineData("Sphere of Safety")]
    public async Task AnAttackTax_IsNotChargedWhileItsSourceHasNoAbilities(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        for (var i = 0; i < 4; i++)
        {
            game.Place(game.Alice, "Forest", ZoneType.Library);
            game.Place(game.Bob, "Forest", ZoneType.Library);
        }

        async Task<int> AttackAsync(int turn)
        {
            if (bears.IsTapped) bears.Untap();
            var life = game.Alice.LifeTotal;
            game.Script(game.Bob).DiscardQueuedAnswers();
            game.Script(game.Bob).QueueAttackers(new CombatPlan([new(bears, game.Alice)]));
            await game.RunTurnAsync(game.Bob, turn);
            return life - game.Alice.LifeTotal;
        }

        Assert.Equal(0, await AttackAsync(2));

        var lose = Lose(game, source);
        Assert.Equal(2, await AttackAsync(4));

        End(game, lose);
        Assert.Equal(0, await AttackAsync(6));
    }

    // ---- the untap step (CR 502.3)

    private static async Task<bool> UntapsAsync(TestGame game, Permanent permanent, Player active, int turn)
    {
        for (var i = 0; i < 2; i++)
        {
            game.Place(game.Alice, "Forest", ZoneType.Library);
            game.Place(game.Bob, "Forest", ZoneType.Library);
        }
        if (!permanent.IsTapped) permanent.Tap();
        await game.RunTurnAsync(active, turn);
        return !permanent.IsTapped;
    }

    // Bender's Waterskin installs its rider as a game builds it. The other binders are reached only through the
    // card's factory, so it is built with the game's own event bus.
    private static async Task<Permanent> EnterUntapSourceAsync(TestGame game, string name)
    {
        var bus = game.Services.EventBus;
        Card? built = name switch
        {
            "Endbringer" => EndbringerFactory.Create(game.Alice, bus),
            "Winter Orb" => WinterOrbFactory.Create(game.Alice, bus),
            _ => null,
        };
        Permanent source;
        if (built is null) source = (Permanent)await game.EnterAsync(game.Alice, name);
        else source = (Permanent)await game.EnterAsync(game.Alice, built);
        await game.ResolveAsync();
        return source;
    }

    [Theory]
    [InlineData("Choke", "Island", false)]
    [InlineData("Nettle Sentinel", null, false)]
    [InlineData("Endbringer", null, true)]
    [InlineData("Bender's Waterskin", null, true)]
    public async Task AnUntapStepRule_IsGoneWhileItsSourceHasNoAbilities(string name, string? victimName, bool extraUntap)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = await EnterUntapSourceAsync(game, name);
        var victim = victimName is null ? source : Put(game, game.Bob, victimName);
        // An extra untap is for another player's untap step; a skip is for the permanent's controller's.
        var active = extraUntap ? game.Bob : victim.Controller!;
        Assert.Equal(extraUntap, await UntapsAsync(game, victim, active, 2));

        var lose = Lose(game, source);
        Assert.Equal(!extraUntap, await UntapsAsync(game, victim, active, 4));

        End(game, lose);
        Assert.Equal(extraUntap, await UntapsAsync(game, victim, active, 6));
    }

    [Fact]
    public async Task AnUntapCap_IsGoneWhileItsSourceHasNoAbilities()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var orb = await EnterUntapSourceAsync(game, "Winter Orb");
        Permanent[] islands = [Put(game, game.Bob, "Island"), Put(game, game.Bob, "Island")];
        var turn = 0;

        async Task<int> UntappedAsync()
        {
            for (var i = 0; i < 2; i++)
            {
                game.Place(game.Alice, "Forest", ZoneType.Library);
                game.Place(game.Bob, "Forest", ZoneType.Library);
            }
            foreach (var island in islands)
                if (!island.IsTapped) island.Tap();
            await game.RunTurnAsync(game.Bob, turn += 2);
            return islands.Count(island => !island.IsTapped);
        }

        Assert.Equal(1, await UntappedAsync());
        var lose = Lose(game, orb);
        Assert.Equal(2, await UntappedAsync());
        End(game, lose);
        Assert.Equal(1, await UntappedAsync());
    }

    [Fact]
    public async Task ALockMadeByAResolvedAbility_StaysWhenItsSourceLosesAllAbilities()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bears = Put(game, game.Bob, "Goblin Guide");
        game.Script(game.Alice).QueueTargets([bears]);
        var mage = (Permanent)await game.EnterAsync(game.Alice, "Tidebinder Mage");
        await game.ResolveAsync();
        Assert.True(bears.IsTapped);
        Lose(game, mage);
        Assert.False(await UntapsAsync(game, bears, game.Bob, 2));
    }

    [Fact]
    public async Task TwoCursedTotems_TheRestrictionHoldsWhileEitherHasItsAbility()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var first = Put(game, game.Alice, "Cursed Totem");
        var second = Put(game, game.Alice, "Cursed Totem");
        var ballista = PutBallista(game, game.Bob);
        Lose(game, first);
        Assert.False(await PingAsync(game, ballista));
        Lose(game, second);
        Assert.True(await PingAsync(game, ballista));
    }

    [Fact]
    public async Task PayingWithACreaturesMana_IsPossibleOnlyWhileCursedTotemHasNoAbilities()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var totem = Put(game, game.Alice, "Cursed Totem");
        Put(game, game.Bob, "Llanowar Elves");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var growth = game.Place(game.Bob, "Giant Growth", ZoneType.Hand);
        Assert.False(await game.CastAsync(game.Bob, growth, bears));
        game.Script(game.Bob).DiscardQueuedAnswers();

        Lose(game, totem);
        Assert.True(await game.CastAsync(game.Bob, growth, bears));
    }

    [Theory]
    [InlineData("Cursed Totem")]
    [InlineData("Ghostly Prison")]
    [InlineData("Bender's Waterskin")]
    public async Task ACopiedGame_ReadsItsOwnSourcesOfAStoreEntry(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        var victim = PutBallista(game, game.Bob);
        source.Tap();
        var lose = Lose(game, source);
        bool Restricts(Player alice, Player bob, Permanent creature, Permanent restrictor,
            AttackRestrictionRegistry costs) => name switch
        {
            "Cursed Totem" => Majik.Core.Rules.ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(
                creature.Abilities.OfType<IActivatedAbility>().Last()),
            "Ghostly Prison" => costs.CostToAttack(creature, alice) > 0,
            _ => UntapStepRestrictions.ExtraUntapsDuring(bob).Contains(restrictor),
        };
        bool Live() => Restricts(game.Alice, game.Bob, victim, source, game.Services.AttackRestrictions);
        Assert.False(Read(game, Live));

        using (var copy = new Majik.Core.Tests.Simulation.GameCopy(game))
        {
            bool Copied() => Restricts(copy.Of(game.Alice), copy.Of(game.Bob), copy.Of(victim), copy.Of(source),
                copy.Services.AttackRestrictions);
            using (copy.Game.EnterScope())
            {
                Assert.False(Copied(), "blank in the copy too");
                copy.Services.Effects.Unregister(copy.Services.Effects.RegisteredEffects
                    .Single(e => DefinedEffects.RemovesAllAbilities(e)));
                Assert.True(Copied(), "the copy's source has its ability back");
            }
        }

        Assert.False(Read(game, Live), "the live game is untouched");
        End(game, lose);
        Assert.True(Read(game, Live));
    }

    // No card registers a block cost, and only goad registers an attack requirement: these two reads are asked
    // for an entry made as a permanent's own registration is, and for one that is nobody's (CR 611.2).
    [Fact]
    public void ABlockCostOrAttackRequirementOfAPermanent_SaysNothingWhileItHasNoAbilities()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = Put(game, game.Alice, "Grizzly Bears");
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var blocker = Put(game, game.Bob, "Grizzly Bears");
        var costs = game.Services.AttackRestrictions;
        using (StandingSource.Of(source))
        {
            costs.Register(new BlockCost((_, _) => 1));
            costs.Register(BlockCost.PerBlocker(_ => 2));
            costs.Register(new AttackRequirement((_, _) => true));
        }
        (int Block, int Charges, int Obeyed) Ask()
        {
            using var scope = game.Game.EnterScope();
            return (costs.CostToBlock(blocker, attacker),
                costs.BlockCharges([new BlockerDeclaration(blocker, attacker)]).Sum(c => c.Generic),
                costs.RequirementsObeyed(attacker, game.Bob));
        }
        Assert.Equal((3, 3, 1), Ask());

        var lose = Lose(game, source);
        Assert.Equal((0, 0, 0), Ask());

        costs.Register(new AttackRequirement((_, _) => true));
        Assert.Equal(1, Ask().Obeyed);

        End(game, lose);
        Assert.Equal((3, 3, 2), Ask());
    }

    // A cap and a subtype skip are kept with their source in a copied game too (CR 502.3).
    [Theory]
    [InlineData("Choke")]
    [InlineData("Winter Orb")]
    public async Task ACopiedGame_ReadsItsOwnSourcesOfAnUntapRule(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = await EnterUntapSourceAsync(game, name);
        Permanent[] islands = [Put(game, game.Bob, "Island"), Put(game, game.Bob, "Island")];
        var lose = Lose(game, source);
        static bool Holds(Player bob, Permanent[] lands) =>
            lands[1].ActiveEffects?.PreventsUntapDuringStep(lands[1]) == true
            || UntapStepRestrictions.ApplyCountCaps(lands, bob).Contains(lands[1]);
        Assert.False(Read(game, () => Holds(game.Bob, islands)));

        using (var copy = new Majik.Core.Tests.Simulation.GameCopy(game))
        using (copy.Game.EnterScope())
        {
            var bob = copy.Of(game.Bob);
            var copied = islands.Select(copy.Of).ToArray();
            Assert.False(Holds(bob, copied), "blank in the copy too");
            copy.Services.Effects.Unregister(copy.Services.Effects.RegisteredEffects
                .Single(e => DefinedEffects.RemovesAllAbilities(e)));
            Assert.True(Holds(bob, copied), "the copy's source has its ability back");
        }

        Assert.False(Read(game, () => Holds(game.Bob, islands)), "the live game is untouched");
        End(game, lose);
        Assert.True(Read(game, () => Holds(game.Bob, islands)));
    }

    [Fact]
    public async Task ACopyOfABlankCursedTotem_RestrictsOnItsOwn()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var original = Put(game, game.Alice, "Cursed Totem");
        var lose = Lose(game, original);
        Permanent token;
        using (game.Game.EnterScope())
            token = Majik.Core.Tokens.TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        await game.ResolveAsync();
        var ballista = PutBallista(game, game.Bob);
        Assert.False(await PingAsync(game, ballista), "the copy has the ability (CR 707.2)");

        Lose(game, token);
        Assert.True(await PingAsync(game, ballista));
        End(game, lose);
        Assert.False(await PingAsync(game, ballista));
    }

    // CR 611.2, 613.7 — an ability another object gave the permanent is not one of those it lost before.
    [Fact]
    public async Task ARestrictionGivenToABlankPermanent_Applies()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var ballista = PutBallista(game, game.Bob);
        Lose(game, bears);
        using (game.Game.EnterScope())
            bears.AddBattlefieldRegistration(() => StaticActivationRestriction.Register(bears, StaticActivationRestriction.IsCreature, includeManaAbilities: true), given: true);
        Assert.False(await PingAsync(game, ballista));
    }

    // CR 508.1h — the total cost is locked in before mana abilities are activated (508.1i).
    [Fact]
    public async Task AnAttackTaxWhoseSourceIsBlankedWhileItIsPaid_IsPaidInFull()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var prison = (Permanent)await game.EnterAsync(game.Alice, "Ghostly Prison");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        Permanent[] lands = [Put(game, game.Bob, "Forest"), Put(game, game.Bob, "Forest")];
        game.Place(game.Bob, "Forest", ZoneType.Library);
        ContinuousEffect? lose = null;
        game.Services.EventBus.Subscribe<Majik.Core.Events.ManaAbilityActivatedEvent>(_ => lose ??= Lose(game, prison));
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(bears, game.Alice)]));
        game.Script(game.Bob).QueueYesNo(true);
        var life = game.Alice.LifeTotal;
        await game.RunTurnAsync(game.Bob, 2);
        Assert.NotNull(lose);
        Assert.All(lands, land => Assert.True(land.IsTapped));
        Assert.Equal(life - 2, game.Alice.LifeTotal);
    }

    // The lifecycle classes that watch the event bus write the entry as the card moves, outside its registration.
    [Fact]
    public async Task ARestrictionWrittenAsItsSourceMoves_IsThatSourcesOwn_AndWhatItsChoiceSetsOffIsNot()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var other = new object();
        var needle = (Permanent)game.Game.CreateCard(game.Alice, "Mind Stone")!;
        new ChosenNameRestrictionLifecycle(needle, game.Alice, _ =>
        {
            Majik.Core.Rules.ActivatedAbilityRestrictions.AddNameRestriction(other, "Sol Ring");
            return "Walking Ballista";
        }, game.Services.EventBus).Attach();
        await game.EnterAsync(game.Alice, needle);
        var ballista = PutBallista(game, game.Bob);
        Assert.False(await PingAsync(game, ballista));

        Lose(game, needle);
        Assert.True(await PingAsync(game, ballista));
        Assert.True(Read(game, () => Majik.Core.Rules.ActivatedAbilityRestrictions.IsNameRestricted("Sol Ring")));

        var totem = (Permanent)game.Game.CreateCard(game.Alice, "Grizzly Bears")!;
        new StaticActivationRestriction(totem, game.Services.EventBus, StaticActivationRestriction.IsCreature, includeManaAbilities: true).Attach();
        await game.EnterAsync(game.Alice, totem);
        Assert.False(await PingAsync(game, ballista));
        Lose(game, totem);
        Assert.True(await PingAsync(game, ballista));
    }

    // CR 701.15b — goad's requirements are the game's, whatever was being installed when they were first made.
    [Fact]
    public void AGoadMadeWhileAPermanentIsInstalled_StaysWhenThatPermanentLosesItsAbilities()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var source = Put(game, game.Alice, "Grizzly Bears");
        var goaded = Put(game, game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope())
        using (StandingSource.Of(source))
            Assert.True(game.Game.Goad(game.Alice, goaded));
        Lose(game, source);
        using var scope = game.Game.EnterScope();
        Assert.Equal(1, game.Services.AttackRestrictions.RequirementsObeyed(goaded, game.Alice));
    }
}
