using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class PrintedManaWardRulesInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WardZeroStillGivesTheCasterTheChoice(bool acknowledge)
    {
        using var game = new TestGame();
        var land = PlaceWard(game, CardDefinition.Land("Ward fixture"), "{0}");
        await PrintedManaWardLineGames.AssertWard(game, land, ["{0}"], acknowledge);
    }

    [Theory]
    [InlineData("{1}{U}")]
    [InlineData("{W/U}")]
    [InlineData("{2/W}")]
    [InlineData("{U/P}")]
    public async Task TheResolutionOfferPaysThePrintedManaSymbols(string price)
    {
        using var game = new TestGame();
        var enchantment = PlaceWard(game, CardDefinition.Enchantment("Ward fixture", "{G}"), price);
        await PrintedManaWardLineGames.AssertWard(game, enchantment, [price], pay: true);
    }

    [Fact]
    public async Task CancelingTheCastAfterTargetChoiceDoesNotPutWardOnTheStack()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Shock"], Battlefield: ["Mountain"]),
            new Seat(Battlefield: ["Archive Dragon"]));
        using var facade = table.Facade;
        var target = table.In(table.Bob, ZoneType.Battlefield, "Archive Dragon");
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        table.PreferTargets.Add(target.InstanceId);
        table.CancelAt = prompt => prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand));
        var fired = new List<TriggeredAbilityTriggeredEvent>();
        facade.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(fired.Add);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(shock)));

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Hand, shock.Zone);
        Assert.DoesNotContain(fired, e => e.Ability is TriggeredAbility { KeywordName: "Ward" });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartingCasterLeavesNoSpellForWardToCounter(bool duringPayment)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Shock"], Battlefield: ["Mountain", "Wastes", "Wastes"]),
            new Seat(Battlefield: ["Tomakul Honor Guard"]), new Seat(), new Seat());
        using var facade = table.Facade;
        var target = table.In(table.Bob, ZoneType.Battlefield, "Tomakul Honor Guard");
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        table.PreferTargets.Add(target.InstanceId);
        var countered = new List<SpellCounteredEvent>();
        facade.EventBus.Subscribe<SpellCounteredEvent>(countered.Add);
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || prompt.PlayerId != table.Alice.Id) return false;
            var now = duringPayment
                ? prompt.YesNoView?.SourceCardName == target.Name
                : table.StackCount == 2 && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));
            if (!now) return false;
            departure = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(shock))).WaitAsync(HangGuard.Bound);

        await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.True(table.Alice.HasLost);
        Assert.Equal(ZoneType.None, shock.Zone);
        Assert.Empty(countered);
    }

    [Fact]
    public async Task PrintedWardCountersATargetingActivation()
    {
        using var game = new TestGame();
        var warded = (Creature)game.Place(game.Bob, "Tomakul Honor Guard");
        var ballista = (Permanent)game.Place(game.Alice, "Walking Ballista");
        CountersService.Add(ballista, CounterType.PlusOnePlusOne, 2);
        var shoot = Assert.Single(ballista.Abilities.OfType<ActivatedAbility>(), ability => ability.TargetRequests.Any());
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, shoot, warded));
        await game.ResolveAsync();

        Assert.Single(fired, e => e.Ability is TriggeredAbility { KeywordName: "Ward" });
        Assert.True(warded.IsPresentOnBattlefield);
        Assert.Equal(0, warded.Damage);
    }

    [Fact]
    public async Task PrintedWardCountersATargetingTriggeredAbility()
    {
        using var game = new TestGame();
        var warded = game.Place(game.Bob, "Tomakul Honor Guard");
        var jellyfish = game.Place(game.Alice, "Man-o'-War", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{2}{U}");
        game.Script(game.Alice).QueueTargets([warded]);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();

        Assert.True(await game.CastAsync(game.Alice, jellyfish));
        await game.ResolveAsync();

        Assert.Single(fired, e => e.Ability is TriggeredAbility { KeywordName: "Ward" });
        Assert.True(((Permanent)warded).IsPresentOnBattlefield);
    }

    [Fact]
    public async Task RedirectingACopyOntoWardCountersOnlyTheCopy()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var warded = (Creature)PlaceWard(game, CardDefinition.Creature("Ward fixture", "{G}", 4, 4), "{2}");
        var ordinary = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{R}");
        var countered = game.Record<SpellCounteredEvent>();

        Assert.True(await game.CastAsync(game.Alice, shock, ordinary));
        var original = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original);
        var copy = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        Assert.True(copy.TryRedirectTarget(0, warded, game.Context(game.Alice)));
        await game.ResolveAsync();

        Assert.Same(copy, Assert.Single(countered).CounteredSpell);
        Assert.Equal(ZoneType.Graveyard, ordinary.Zone);
        Assert.Equal(0, warded.Damage);
    }

    [Fact]
    public async Task DistinctTargetWordsStillFireEachWardOnlyOnce()
    {
        using var game = new TestGame();
        var wardedDefinition = CardDefinition.Creature("Ward fixture", "{G}", 4, 4)
            .WithAbility(new PrintedManaWardDef(new CostDef.Mana("{1}")))
            .WithAbility(new PrintedManaWardDef(new CostDef.Mana("{2}"))).Build();
        var warded = (Creature)game.Place(game.Bob, DefinitionBuild.Build(wardedDefinition, game.Bob));
        var target = TargetSpec.CreaturePermanent;
        var damage = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(1)),
            new EffectDef.DealDamage(new Affected.Target(1), new QuantityDef.Fixed(1))));
        var spellDefinition = CardDefinition.Instant("Two targets fixture", "{R}")
            .WithSpell(new SpellDef(Seq.Of(target, target), damage)).Build();
        var spell = game.Place(game.Alice, DefinitionBuild.Build(spellDefinition, game.Alice), ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{3}{R}");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();

        Assert.True(await game.CastAsync(game.Alice, spell, warded, warded));
        await game.ResolveAsync();

        Assert.Equal(2, fired.Count(e => e.Ability is TriggeredAbility { KeywordName: "Ward" }));
        Assert.Equal(2, warded.Damage);
    }

    // Aboleth Spawn's ward is bound to its factory's card, Archive Dragon's is in its definition.
    [Theory]
    [InlineData("Aboleth Spawn")]
    [InlineData("Archive Dragon")]
    public async Task ACopyHasTheWardOnceAndOnlyWhileItIsACopy(string name)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Island", 10)]);
        using var game = new TestGame(seat, seat);
        var original = (Permanent)game.Place(game.Bob, name);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var warded = (Permanent)game.Place(game.Bob, name);
        CopyEffects.RegisterCopy(game.Services.Effects, bears, original, expiresAtEndOfTurn: true);
        CopyEffects.RegisterCopy(game.Services.Effects, warded, (Permanent)game.Place(game.Bob, "Hill Giant"), expiresAtEndOfTurn: true);
        Assert.Equal(["{2}"], Wards(bears));
        Assert.Empty(Wards(warded));

        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "{R}");
        var countered = game.Record<SpellCounteredEvent>();
        game.SetTurn(game.Alice);
        Assert.True(await game.CastAsync(game.Alice, shock, bears));
        await game.ResolveAsync();
        Assert.Same(shock, Assert.Single(countered).CounteredSpell.Card);

        await game.RunTurnAsync(game.Alice);
        Assert.Empty(Wards(bears));
        Assert.Equal(["{2}"], Wards(warded));
    }

    [Theory]
    [InlineData("Aboleth Spawn")]
    [InlineData("Archive Dragon")]
    public async Task APermanentThatLosesItsAbilitiesGetsItsOneWardBack(string name)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Island", 10)]);
        using var game = new TestGame(seat, seat);
        var warded = (Permanent)game.Place(game.Bob, name);
        var trickster = game.Place(game.Alice, "Merfolk Trickster", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{2}{U}{U}");
        game.Script(game.Alice).QueueTargets([warded]);
        game.Script(game.Alice).QueueYesNo(true);

        Assert.True(await game.CastAsync(game.Alice, trickster));
        await game.ResolveAsync();
        Assert.True(warded.IsTapped);
        Assert.Empty(Wards(warded));

        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.CastAsync(game.Alice, shock, warded));
        await game.ResolveAsync();
        Assert.Equal(2, ((Creature)warded).Damage);

        await game.RunTurnAsync(game.Alice);
        Assert.Equal(["{2}"], Wards(warded));
    }

    private static string[] Wards(Permanent permanent) =>
        [.. permanent.Abilities.OfType<TriggeredAbility>().Where(ability => ability.KeywordName == "Ward")
            .Select(ability => (ability.Program as TriggerProgram.WardProgram)?.Mana?.ToBraceString() ?? "not mana")];

    [Fact]
    public async Task APhasedPermanentCannotBeTargetedAndKeepsItsWardAfterPhasingIn()
    {
        using var game = new TestGame();
        var warded = PlaceWard(game, CardDefinition.Creature("Ward fixture", "{G}", 4, 4), "{2}");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{R}");
        var original = warded.Ref;
        PhaseGroups.Apply([warded], []);

        Assert.False(warded.IsPresentOnBattlefield);
        Assert.False(TargetEvaluator.CanTarget(warded, new TargetChooser(game.Alice, shock, SourceIsSpell: true)));
        PhaseGroups.Apply([], [warded]);
        Assert.Equal(original, warded.Ref);
        var countered = game.Record<SpellCounteredEvent>();

        Assert.True(await game.CastAsync(game.Alice, shock, warded));
        await game.ResolveAsync();

        Assert.Same(shock, Assert.Single(countered).CounteredSpell.Card);
    }

    [Fact]
    public async Task AResolvedWardStillRemembersTheSpellAfterItsSourceBlinks()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var warded = PlaceWard(game, CardDefinition.Creature("Ward fixture", "{G}", 4, 4), "{2}");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{R}");
        var original = warded.Ref;
        var countered = game.Record<SpellCounteredEvent>();

        Assert.True(await game.CastAsync(game.Alice, shock, warded));
        game.Leave(warded, ZoneType.Exile);
        game.Services.Zones.MoveCard(warded, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        Assert.NotEqual(original, warded.Ref);
        await game.ResolveAsync();

        Assert.Same(shock, Assert.Single(countered).CounteredSpell.Card);
        Assert.True(warded.IsPresentOnBattlefield);
    }

    [Fact]
    public async Task ASearchForkCanPayThePendingPrintedWardWhileTheLiveCasterDeclines()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var warded = (Creature)game.Place(game.Bob, "Archive Dragon");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{2}{R}");
        Assert.True(await game.CastAsync(game.Alice, shock, warded));

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new HeuristicBotAgent(),
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forkWarded = (Creature)fork.State.CopyOf(warded);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Assert.Equal(2, forkWarded.Damage);
        Assert.Equal(0, warded.Damage);
        game.Script(game.Alice).QueueYesNo(false);
        var countered = game.Record<SpellCounteredEvent>();
        await game.ResolveAsync();

        Assert.Same(shock, Assert.Single(countered).CounteredSpell.Card);
        Assert.Equal(0, warded.Damage);
    }

    [Fact]
    public async Task AnUncounterableRemovalSpellStillResolvesWhenWardIsUnpaid()
    {
        using var game = new TestGame();
        var warded = PlaceWard(game, CardDefinition.Artifact("Ward fixture", "{2}"), "{2}");
        var removal = game.Place(game.Alice, "Abrupt Decay", ZoneType.Hand);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        var countered = game.Record<SpellCounteredEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{B}{G}");

        Assert.True(await game.CastAsync(game.Alice, removal, warded));
        await game.ResolveAsync();

        Assert.Single(fired, e => e.Ability is TriggeredAbility { KeywordName: "Ward" });
        Assert.Empty(countered);
        Assert.Equal(ZoneType.Graveyard, warded.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task SingleTargetAnnouncementsEmitOneFiringPerWardedTarget(int count)
    {
        var first = await Play();
        var second = await Play();
        Assert.Equal(first.Fingerprint, second.Fingerprint);
        output.WriteLine($"{count} warded permanents, {second.Firings} firings, {second.Bytes:N0} allocated bytes during announcements and resolution.");

        async Task<(string Fingerprint, int Firings, long Bytes)> Play()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(861));
            using var game = new TestGame(seed: 861);
            var ward = CardDefinition.Creature("Ward fixture", "{G}", 4, 4)
                .WithAbility(new PrintedManaWardDef(new CostDef.Mana("{2}"))).Build();
            var board = Enumerable.Range(0, 100).Select(index => index < count
                ? (Permanent)game.Place(game.Bob, DefinitionBuild.Build(ward, game.Bob))
                : (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
            var spells = board.Select(_ => game.Place(game.Alice, "Shock", ZoneType.Hand)).ToArray();
            game.SetTurn(game.Alice);
            var fired = game.Record<TriggeredAbilityTriggeredEvent>();

            var allocated = await AllocationMeasurement.ObserveProcessBytesAsync(async () =>
            {
                for (var i = 0; i < board.Length; i++)
                {
                    game.AddMana(game.Alice, "{R}");
                    Assert.True(await game.CastAsync(game.Alice, spells[i], board[i]));
                    await game.ResolveAsync();
                }
            });

            Assert.Equal(count, fired.Count(e => e.Ability is TriggeredAbility { KeywordName: "Ward" }));
            return (StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount), fired.Count, allocated);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsPayAffordableWardToKeepTheirRemoval(bool desktop, bool useLands)
    {
        using var game = new TestGame();
        var warded = PlaceWard(game, CardDefinition.Creature("Ward fixture", "{G}", 7, 7), "{2}");
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, useLands ? "{1}{B}{B}" : "{3}{B}{B}");
        var lands = useLands
            ? new[] { (Permanent)game.Place(game.Alice, "Wastes"), (Permanent)game.Place(game.Alice, "Wastes") }
            : [];
        game.SetAgent(game.Alice, desktop ? Majik.Bot.BotSeat.Create(game.Alice, "Burn", seed: 1) : new HeuristicBotAgent());

        Assert.True(await game.CastAsync(game.Alice, murder));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, warded.Zone);
        Assert.Empty(game.Alice.ManaPool.Units);
        Assert.All(lands, land => Assert.True(land.IsTapped));
    }

    [Fact]
    public async Task AReplayOfAPrintedWardChoiceCountersTheSameSpell()
    {
        const int seed = 861;
        LiveTable Position()
        {
            var position = LiveTable.Create(new Seat(Hand: ["Shock"], Battlefield: ["Mountain", "Wastes", "Wastes"]),
                new Seat(Battlefield: ["Archive Dragon"]));
            position.Seed = seed;
            position.KeepOpeningHands = true;
            return position;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var target = table.In(table.Bob, ZoneType.Battlefield, "Archive Dragon");
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        table.PreferTargets.Add(target.InstanceId);
        table.YesNoAnswer = false;
        var countered = new List<string>();
        string? beforeReplay = null;
        facade.EventBus.Subscribe<SpellCounteredEvent>(e =>
        {
            countered.Add(e.CounteredSpell.Card.Name);
            beforeReplay = Fingerprint(facade);
        });
        GameSnapshot? saved = null;
        await table.RunAsync(table.InMain(() => LiveTable.Cast(shock), () =>
        {
            saved = facade.SaveSnapshot();
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Equal("Shock", Assert.Single(countered));
        Assert.NotNull(saved);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayCounters = new List<string>();
        string? afterReplay = null;
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade,
            f => f.EventBus.Subscribe<SpellCounteredEvent>(e =>
            {
                replayCounters.Add(e.CounteredSpell.Card.Name);
                afterReplay = Fingerprint(f);
            }));
        Assert.Equal(countered, replayCounters);
        Assert.Equal(beforeReplay, afterReplay);

        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Services.Triggers.PendingCount);
    }

    private static Permanent PlaceWard(TestGame game, CardDefinitionBuilder builder, string price) =>
        (Permanent)game.Place(game.Bob, DefinitionBuild.Build(
            builder.WithAbility(new PrintedManaWardDef(new CostDef.Mana(price))).Build(), game.Bob));
}
