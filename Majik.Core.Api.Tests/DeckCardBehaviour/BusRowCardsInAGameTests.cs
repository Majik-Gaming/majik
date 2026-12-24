using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5844 (step 6 of #3819) — the ten cards whose factories take the card build
/// context in place of a bus-taking overload. Each line whose wiring moved is
/// played in a live game and in a copy of it, with the cards as a deck builds them.
/// </summary>
public sealed class BusRowCardsInAGameTests
{
    private static readonly string[] Library = Enumerable.Repeat("Wastes", 12).ToArray();

    [Theory]
    [InlineData("Basking Broodscale")]
    [InlineData("Chromatic Lantern")]
    [InlineData("Dress Down")]
    [InlineData("Enduring Vitality")]
    [InlineData("Goblin Engineer")]
    [InlineData("It That Betrays")]
    [InlineData("Krenko, Baron of Tin Street")]
    [InlineData("Pteramander")]
    [InlineData("Vampiric Rites")]
    public void ADeckBuildsTheCard_ThroughItsContextFactory(string name) =>
        NamedCardFactory.ContextEntryPointNames.Should().Contain(name);

    // ================================================================ Adapt (CR 701.46a)

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BaskingBroodscale_Adapting_TriggersItsSpawn(bool inACopy)
    {
        using var table = new Table(inACopy);
        var broodscale = table.Place(table.Game.Alice, "Basking Broodscale");
        table.Begin();
        var creature = (Creature)table.In(broodscale);
        table.AddMana("1G");
        table.AliceAnswers.QueueYesNo(true);

        (await table.Activate(creature)).Should().BeTrue();
        await table.Resolve();

        creature.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Should().ContainSingle(p => p.HasSubtype(CardSubtype.Spawn));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pteramander_Adapts_ForItsReducedCost_AndOnlyOnce(bool inACopy)
    {
        using var table = new Table(inACopy);
        var pteramander = table.Place(table.Game.Alice, "Pteramander");
        for (var i = 0; i < 7; i++) table.Place(table.Game.Alice, "Opt", ZoneType.Graveyard);
        table.Begin();
        var creature = (Creature)table.In(pteramander);
        var placed = table.Record<CounterAddedEvent>();
        table.AddMana("U");

        (await table.Activate(creature)).Should().BeTrue("{7}{U} costs {U} with seven instants in the graveyard");
        await table.Resolve();

        creature.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(4);
        placed.Should().ContainSingle(e => ReferenceEquals(e.Target, creature));

        table.AddMana("U");
        (await table.Activate(creature)).Should().BeTrue("adapt may be activated again");
        await table.Resolve();
        creature.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(4, "it has +1/+1 counters (CR 701.46a)");
        placed.Should().ContainSingle();
    }

    // ================================================================ Annihilator (CR 702.86a)

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItThatBetrays_Attacking_TakesWhatAnnihilatorMakesBeSacrificed(bool inACopy)
    {
        using var table = new Table(inACopy);
        var betrayer = table.Place(table.Game.Alice, "It That Betrays");
        var memnite = table.Place(table.Game.Bob, "Memnite");
        var wastes = table.Place(table.Game.Bob, "Wastes");
        table.Begin();
        table.AliceAnswers.QueueAttackers(new CombatPlan(
            [new AttackerDeclaration((Creature)table.In(betrayer), table.Bob)]));

        await table.RunTurn();

        table.Bob.LifeTotal.Should().Be(9);
        foreach (var taken in new[] { table.In(memnite), table.In(wastes) })
        {
            taken.Zone.Should().Be(ZoneType.Battlefield);
            ((Permanent)taken).Controller.Should().BeSameAs(table.Alice);
        }
    }

    // ================================================================ Sacrifice costs (CR 602.2b, 701.21a)

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Krenko_SacrificesAnArtifact_CountersEachGoblin_AndMayMakeAGoblin(bool inACopy)
    {
        using var table = new Table(inACopy);
        var krenko = table.Place(table.Game.Alice, "Krenko, Baron of Tin Street");
        var guide = table.Place(table.Game.Alice, "Goblin Guide");
        var thopter = table.Place(table.Game.Alice, "Ornithopter");
        table.Begin();
        var sacrificed = table.Record<PermanentSacrificedEvent>();
        table.AddMana("R");
        table.AliceAnswers.QueueYesNo(true);

        (await table.Activate((Permanent)table.In(krenko))).Should().BeTrue();
        await table.Resolve();

        sacrificed.Should().ContainSingle();
        table.In(thopter).Zone.Should().Be(ZoneType.Graveyard);
        foreach (var goblin in new[] { table.In(krenko), table.In(guide) })
            ((Permanent)goblin).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        table.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Goblin Token");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoblinEngineer_SacrificesAnArtifact_AndReturnsOne(bool inACopy)
    {
        using var table = new Table(inACopy);
        var engineer = table.Place(table.Game.Alice, "Goblin Engineer");
        var dead = table.Place(table.Game.Alice, "Memnite", ZoneType.Graveyard);
        var thopter = table.Place(table.Game.Alice, "Ornithopter");
        table.Begin();
        var sacrificed = table.Record<PermanentSacrificedEvent>();
        table.AddMana("R");

        (await table.Activate((Permanent)table.In(engineer))).Should().BeTrue();
        await table.Resolve();

        sacrificed.Should().ContainSingle();
        table.In(thopter).Zone.Should().Be(ZoneType.Graveyard);
        table.In(dead).Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VampiricRites_SacrificesACreature_GainsOneAndDraws(bool inACopy)
    {
        using var table = new Table(inACopy);
        var rites = table.Place(table.Game.Alice, "Vampiric Rites");
        var memnite = table.Place(table.Game.Alice, "Memnite");
        table.Begin();
        var sacrificed = table.Record<PermanentSacrificedEvent>();
        table.AddMana("1B");

        (await table.Activate((Permanent)table.In(rites))).Should().BeTrue();
        await table.Resolve();

        sacrificed.Should().ContainSingle();
        table.In(memnite).Zone.Should().Be(ZoneType.Graveyard);
        table.Alice.LifeTotal.Should().Be(21);
        table.Alice.Zones.Hand.GetCards().Should().ContainSingle();
    }

    // ================================================================ Storm (CR 702.40a)

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GalvanicRelay_StormCopiesItForEachSpellCastBeforeIt(bool inACopy)
    {
        using var table = new Table(inACopy);
        var bolt = table.Place(table.Game.Alice, "Lightning Bolt", ZoneType.Hand);
        var theirs = table.Place(table.Game.Bob, "Lightning Bolt", ZoneType.Hand);
        var relay = table.Place(table.Game.Alice, "Galvanic Relay", ZoneType.Hand);
        table.Begin();
        table.AddMana("R");
        (await table.Cast(table.In(bolt), table.Bob)).Should().BeTrue();
        await table.Resolve();
        // CR 702.40a — any player's spell counts.
        table.CastUnchecked(table.In(theirs), new Effect("nothing", () => { }), table.Bob);
        await table.Resolve();

        // The card's own spell is refused (#4408), so it is put on the stack as cast.
        var resolutions = 0;
        table.CastUnchecked(table.In(relay), new Effect("count", () => resolutions++));
        await table.Resolve();

        resolutions.Should().Be(3, "the spell and one copy for each of the two cast before it");
    }

    [Fact]
    public async Task GalvanicRelay_InACopyTakenAfterTwoSpells_CountsThem()
    {
        using var table = new Table(inACopy: false);
        var bolts = new[]
        {
            table.Place(table.Game.Alice, "Lightning Bolt", ZoneType.Hand),
            table.Place(table.Game.Alice, "Lightning Bolt", ZoneType.Hand),
        };
        var relay = table.Place(table.Game.Alice, "Galvanic Relay", ZoneType.Hand);
        table.Begin();
        foreach (var bolt in bolts)
        {
            table.AddMana("R");
            (await table.Cast(bolt, table.Bob)).Should().BeTrue();
            await table.Resolve();
        }
        table.TakeCopy();

        var resolutions = 0;
        table.CastUnchecked(table.In(relay), new Effect("count", () => resolutions++));
        await table.Resolve();

        resolutions.Should().Be(3);
        table.Game.Services.TurnState.SpellsCast.Should().HaveCount(2, "the copy's casts are its own");
    }

    [Fact]
    public async Task Grapeshot_CopiedWithItsStormTriggerWaiting_IsCopiedInTheCopy()
    {
        using var table = new Table(inACopy: false);
        var bolt = table.Place(table.Game.Alice, "Lightning Bolt", ZoneType.Hand);
        var shot = table.Place(table.Game.Alice, "Grapeshot", ZoneType.Hand);
        table.Begin();
        table.AddMana("R");
        (await table.Cast(bolt, table.Bob)).Should().BeTrue();
        await table.Resolve();
        table.AddMana("1R");
        (await table.Cast(shot, table.Bob)).Should().BeTrue();
        table.TakeCopy();
        table.AliceAnswers.QueueTargets([]); // the copy keeps Bob (CR 707.10c)

        await table.Resolve();

        table.Bob.LifeTotal.Should().Be(20 - 3 - 2, "Grapeshot and one copy of it");
    }

    /// <summary>CR 608.2h — the countered spell is copied as it last was, and the copy
    /// of the game holds its own of that too.</summary>
    [Fact]
    public async Task Grapeshot_CopiedAfterItLeftTheStack_IsStillCopiedInTheCopy()
    {
        using var table = new Table(inACopy: false);
        var bolt = table.Place(table.Game.Alice, "Lightning Bolt", ZoneType.Hand);
        var shot = table.Place(table.Game.Alice, "Grapeshot", ZoneType.Hand);
        table.Begin();
        table.AddMana("R");
        (await table.Cast(bolt, table.Bob)).Should().BeTrue();
        await table.Resolve();
        table.AddMana("1R");
        (await table.Cast(shot, table.Bob)).Should().BeTrue();
        var spell = table.Game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single();
        Majik.Core.CardData.OracleSpellBinder.RemoveFromStack(table.Game.Services.Stack, spell).Should().BeTrue();
        table.Move(shot, ZoneType.Stack, ZoneType.Graveyard, table.Game.Alice);
        table.TakeCopy();
        table.AliceAnswers.QueueTargets([]);

        await table.Resolve();

        table.Bob.LifeTotal.Should().Be(20 - 3 - 1, "the storm copy, at the copy's Bob");
        table.Game.Bob.LifeTotal.Should().Be(17, "the copied game is untouched");
    }

    [Fact]
    public async Task Grapeshot_AfterAHundredSpells_ResolvesAHundredCopies()
    {
        using var table = new Table(inACopy: false);
        var shot = table.Place(table.Game.Alice, "Grapeshot", ZoneType.Hand);
        var earlier = Enumerable.Range(0, 100)
            .Select(_ => table.Place(table.Game.Alice, "Lightning Bolt", ZoneType.Hand)).ToList();
        table.Game.Bob.GainLife(200);
        table.Begin();
        foreach (var card in earlier)
        {
            table.CastUnchecked(card, new Effect("nothing", () => { }));
            await table.Resolve();
        }
        table.AddMana("1R");
        var hits = table.Record<DamageDealtEvent>();
        (await table.Cast(shot, table.Bob)).Should().BeTrue();
        for (var copy = 0; copy < 100; copy++) table.AliceAnswers.QueueTargets([]);

        await table.Resolve();

        hits.Should().HaveCount(101);
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#4408")]
    public async Task GalvanicRelay_CastAfterOneSpell_ExilesTwoCards()
    {
        using var table = new Table(inACopy: false);
        var bolt = table.Place(table.Game.Alice, "Lightning Bolt", ZoneType.Hand);
        var relay = table.Place(table.Game.Alice, "Galvanic Relay", ZoneType.Hand);
        table.Begin();
        table.AddMana("R2R");
        (await table.Cast(bolt, table.Bob)).Should().BeTrue();
        await table.Resolve();

        (await table.Cast(relay)).Should().BeTrue();
        await table.Resolve();

        table.Alice.Zones.Exile.GetCards().Should().HaveCount(2);
    }

    // ================================================================ Granted mana abilities (CR 613.1f)

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChromaticLantern_ALandYouControl_PaysAnyColor_WhileItIsThere(bool inACopy)
    {
        using var table = new Table(inACopy);
        var lantern = table.Place(table.Game.Alice, "Chromatic Lantern");
        var wastes = table.Place(table.Game.Alice, "Wastes");
        var spare = table.Place(table.Game.Alice, "Wastes", ZoneType.Hand);
        var bolts = new[]
        {
            table.Place(table.Game.Alice, "Lightning Bolt", ZoneType.Hand),
            table.Place(table.Game.Alice, "Lightning Bolt", ZoneType.Hand),
        };
        table.Begin();
        table.AliceAnswers.QueueManaFrom(table.In(wastes));

        (await table.Cast(table.In(bolts[0]), table.Bob)).Should().BeTrue("Wastes taps for {R}");
        await table.Resolve();

        ((Permanent)table.In(wastes)).IsTapped.Should().BeTrue();
        table.Bob.LifeTotal.Should().Be(17);

        table.Move(table.In(lantern), ZoneType.Battlefield, ZoneType.Exile, table.Alice);
        table.Move(table.In(spare), ZoneType.Hand, ZoneType.Battlefield, table.Alice);
        (await table.Cast(table.In(bolts[1]), table.Bob)).Should().BeFalse("Wastes makes only {C} again");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnduringVitality_ACreatureYouControl_PaysAnyColor_WhileItIsThere(bool inACopy)
    {
        using var table = new Table(inACopy);
        var vitality = table.Place(table.Game.Alice, "Enduring Vitality");
        var memnite = table.Place(table.Game.Alice, "Memnite");
        var spare = table.Place(table.Game.Alice, "Memnite", ZoneType.Hand);
        var bolts = new[]
        {
            table.Place(table.Game.Alice, "Lightning Bolt", ZoneType.Hand),
            table.Place(table.Game.Alice, "Lightning Bolt", ZoneType.Hand),
        };
        table.Begin();
        table.AliceAnswers.QueueManaFrom(table.In(memnite));

        (await table.Cast(table.In(bolts[0]), table.Bob)).Should().BeTrue("Memnite taps for {R}");
        await table.Resolve();

        ((Permanent)table.In(memnite)).IsTapped.Should().BeTrue();
        table.Bob.LifeTotal.Should().Be(17);

        table.Move(table.In(vitality), ZoneType.Battlefield, ZoneType.Exile, table.Alice);
        table.Move(table.In(spare), ZoneType.Hand, ZoneType.Battlefield, table.Alice);
        (await table.Cast(table.In(bolts[1]), table.Bob)).Should().BeFalse("no creature has a mana ability");
    }

    // ================================================================ Dress Down (CR 613.1f, 611.3a)

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DressDown_CreaturesLoseAllAbilities_UntilItIsSacrificed(bool inACopy)
    {
        using var table = new Table(inACopy);
        var angel = table.Place(table.Game.Bob, "Serra Angel");
        var later = table.Place(table.Game.Alice, "Serra Angel", ZoneType.Hand);
        var dressDown = table.Place(table.Game.Alice, "Dress Down", ZoneType.Hand);
        table.Begin();
        table.AddMana("1U");

        (await table.Cast(table.In(dressDown))).Should().BeTrue();
        await table.Resolve();

        table.Alice.Zones.Hand.GetCards().Should().HaveCount(2, "the Angel, and the card drawn on entry");
        table.Move(table.In(later), ZoneType.Hand, ZoneType.Battlefield, table.Alice);
        foreach (var creature in new[] { (Creature)table.In(angel), (Creature)table.In(later) })
        {
            creature.Abilities.Should().BeEmpty();
            (creature.Power, creature.Toughness).Should().Be((4, 4), "it sets no power or toughness");
        }

        await table.BeginStep(StepStateType.End);

        table.In(dressDown).Zone.Should().Be(ZoneType.Graveyard);
        ((Creature)table.In(angel)).Abilities.Should().NotBeEmpty();
        ((Creature)table.In(later)).Abilities.Should().NotBeEmpty();
    }

    // ================================================================ Another controller, three seats (CR 109.5)

    private static TestGame ThreeSeats() =>
        new(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));

    private static void GiveControl(TestGame game, Permanent permanent, Player to)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Effects.Register(ControlEffects.Gain(permanent, to));
    }

    [Fact]
    public async Task DressDown_UnderAnotherController_StripsEveryPlayersCreatures_AndTheySacrificeIt()
    {
        using var game = ThreeSeats();
        var angels = game.Players.Select(p => (Creature)game.Place(p, "Serra Angel")).ToList();
        var dressDown = (Permanent)game.Enter(game.Alice, "Dress Down");
        await game.ResolveAsync();

        GiveControl(game, dressDown, game.Bob);

        angels.Should().OnlyContain(angel => !angel.Abilities.Any());

        await game.BeginStepAsync(StepStateType.End);

        game.Alice.Zones.Graveyard.GetCards().Should().Contain(dressDown, "it goes to its owner's graveyard (CR 400.3)");
        angels.Should().OnlyContain(angel => angel.Abilities.Any());
    }

    [Fact]
    public void ChromaticLantern_UnderAnotherController_GrantsToTheirLandsOnly()
    {
        using var game = ThreeSeats();
        var lands = game.Players.Select(p => (Permanent)game.Place(p, "Wastes")).ToList();
        var lantern = (Permanent)game.Place(game.Alice, "Chromatic Lantern");

        GiveControl(game, lantern, game.Bob);

        lands.Where(land => EffectiveManaAbilities.For(land, game.Services.Effects, land.Controller!)
                .Any(a => a.ManaGenerated.Blue == 1))
            .Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Bob);
    }

    // ================================================================ The table

    /// <summary>
    /// Two seats set up in a live game, then played there or, after
    /// <see cref="Begin"/>, in a copy of it (as the bot's search makes one).
    /// </summary>
    private sealed class Table(bool inACopy) : IDisposable
    {
        private SandboxGame? _copy;
        private IDisposable? _open;

        public TestGame Game { get; } = new(alice: new(Deck: Library), bob: new(Deck: Library));

        public ScriptedAgent AliceAnswers { get; } = new() { PlainAnswers = true };

        private ScriptedAgent BobAnswers { get; } = new() { PlainAnswers = true };

        public Player Alice => _copy?.State.PlayerFor(Game.Alice) ?? Game.Alice;

        public Player Bob => _copy?.State.PlayerFor(Game.Bob) ?? Game.Bob;

        private IEventBus Bus => _copy?.Bus ?? Game.Services.EventBus;

        public Card Place(Player player, string name, ZoneType zone = ZoneType.Battlefield) =>
            Game.Place(player, name, zone);

        public void Begin()
        {
            if (inACopy)
            {
                TakeCopy();
                return;
            }

            Game.SetAgent(Game.Alice, AliceAnswers);
            Game.SetAgent(Game.Bob, BobAnswers);
        }

        /// <summary>From here on, plays in a copy of the game as it stands now.</summary>
        public void TakeCopy()
        {
            _copy = SandboxGame.From(Game.Players, new GameRandom(1),
                p => p.Name == Game.Alice.Name ? AliceAnswers : BobAnswers,
                Game.Services.Stack, Game.Services.TurnState, EmbeddedCardRepository.Shared);
            _open = _copy.Driver.Open();
            _copy.Driver.SetPosition(Alice, 1, StepStateType.PreCombatMain);
        }

        /// <summary>This game's object for a card placed before <see cref="Begin"/>.</summary>
        public Card In(Card card) => (Card?)_copy?.State.CardMap[card.InstanceId] ?? card;

        public void AddMana(string mana)
        {
            if (_copy is null) Game.AddMana(Game.Alice, mana);
            else StartingMana.AddManaToPool(Alice, ManaCost.Parse(mana));
        }

        public List<T> Record<T>()
            where T : GameEvent
        {
            var seen = new List<T>();
            Bus.Subscribe<T>(seen.Add);
            return seen;
        }

        private Task<bool> Act(PriorityAction action) =>
            _copy is null ? Game.ActAsync(Game.Alice, action) : _copy.Driver.ActAsync(Alice, action);

        public Task<bool> Cast(Card card, params object[] targets)
        {
            foreach (var target in targets) AliceAnswers.QueueTargets([target]);
            return Act(new PriorityAction.CastSpell(card, []));
        }

        public Task<bool> Activate(Permanent permanent) => Act(new PriorityAction.ActivateAbility(
            permanent.Abilities.OfType<ActivatedAbility>().Single(), []));

        /// <summary><paramref name="card"/> of <paramref name="caster"/> (Alice by default) goes on
        /// the stack with <paramref name="effect"/> and is announced as cast, without the cast
        /// pipeline.</summary>
        public void CastUnchecked(Card card, IEffect effect, Player? caster = null)
        {
            var by = caster ?? Alice;
            using var scope = _copy is null ? Game.Game.EnterScope() : null;
            var services = _copy?.Game.Services ?? Game.Services;
            (_copy?.Game ?? Game.Game).Place(by, card, ZoneType.Stack);
            var spell = new Majik.Core.Spells.Spell(card, by, effects: [effect]);
            services.Stack.Push(spell);
            Bus.Publish(new SpellCastEvent(spell));
        }

        public void Move(Card card, ZoneType from, ZoneType to, Player controller)
        {
            using var scope = _copy is null ? Game.Game.EnterScope() : null;
            (_copy?.Game.Services ?? Game.Services).Zones.MoveCard(card, from, to, controller);
        }

        public Task Resolve() => _copy is null ? Game.ResolveAsync() : _copy.Driver.PriorityRoundAsync();

        public Task BeginStep(StepStateType step)
        {
            if (_copy is null) return Game.BeginStepAsync(step);
            _copy.Driver.BeginStep(step);
            return _copy.Driver.PriorityRoundAsync();
        }

        public Task RunTurn() =>
            _copy is null ? Game.RunTurnAsync(Game.Alice) : _copy.Driver.RunTurnAsync(Alice, 2);

        public void Dispose()
        {
            _open?.Dispose();
            Game.Dispose();
        }
    }
}
