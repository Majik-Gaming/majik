using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[This] becomes a copy of target X until end of turn" (CR 707.2, 707.4, 707.9, 514.2, 608.2b) in real games,
/// with the three cards it makes playable, each line as printed.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class BecomeCopyActivationInAGameTests
{
    private const string Planet = "Shore Leave Planet";
    private const string Mirror = "Mirage Mirror";
    private const string Impossible = "Impossible Man";

    // ── The three cards, every line ────────────────────────────────────────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ShoreLeavePlanetEntersTappedTapsForBlueAndBecomesARobotArtifactCopy(int seats)
    {
        using var game = Table(seats);
        var planet = (Permanent)game.Place(game.Alice, Planet, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand((Land)planet))).Should().BeTrue();
        planet.IsTapped.Should().BeTrue();
        planet.Untap();
        EffectiveManaAbilities.For(planet, game.Services.Effects, game.Alice).Select(a => a.ManaGenerated)
            .Should().Contain(ManaCost.Parse("U"));
        var thalia = (Permanent)game.Place(game.Alice, "Thalia, Guardian of Thraben");

        await Activate(game, game.Alice, planet, "4U", thalia);

        var actual = game.Services.Effects.Compute(planet);
        actual.Name.Should().Be("Thalia, Guardian of Thraben");
        actual.Types.Should().Contain([CardType.Creature, CardType.Artifact]).And.NotContain(CardType.Land);
        actual.Subtypes.Should().Contain(CardSubtype.Robot);
        planet.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse("except it isn't legendary (CR 707.9)");
        planet.HasEffectiveKeyword("First strike").Should().BeTrue();
        game.CheckStateBasedActions();
        planet.Zone.Should().Be(ZoneType.Battlefield, "no legend rule: it isn't legendary (CR 704.5j)");
        thalia.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2, "Grizzly Bears")]
    [InlineData(4, "Grizzly Bears")]
    [InlineData(2, "Sol Ring")]
    [InlineData(4, "Phyrexian Arena")]
    [InlineData(2, "Volcanic Island")]
    public async Task MirageMirrorBecomesAnyOfItsFourKindsAtAnySeat(int seats, string target)
    {
        using var game = Table(seats, Library);
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        var original = (Permanent)game.Place(game.Game.PlayersAsSetUp[seats - 1], target);

        await Activate(game, game.Alice, mirror, "2", original);

        game.Services.Effects.Compute(mirror).Name.Should().Be(target);
        await game.RunTurnAsync(game.Alice);
        game.Services.Effects.Compute(mirror).Name.Should().Be(Mirror);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ImpossibleManFliesAndKeepsItsNameAsACopyOfAnotherPermanent(int seats)
    {
        using var game = Table(seats);
        var man = (Permanent)game.Place(game.Alice, Impossible);
        man.HasEffectiveKeyword("Flying").Should().BeTrue();
        var giant = (Permanent)game.Place(game.Game.PlayersAsSetUp[seats - 1], "Hill Giant");
        game.Script(game.Alice).QueueTargets([giant]);

        await Activate(game, game.Alice, man, "2U", giant);

        var offered = game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates;
        offered.Should().NotContain(man, "another target (CR 115.1)");
        var actual = game.Services.Effects.Compute(man);
        actual.Name.Should().Be(Impossible);
        (man.GetEffectivePower(), man.GetEffectiveToughness()).Should().Be((3, 3));
        man.HasEffectiveKeyword("Flying").Should().BeFalse("only copiable values of the Giant");
        man.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse("the Giant is not legendary");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheThreeCardsAreAdmittedInCommander(int seats) =>
        CardPlayability.RefusedIn([Planet, Mirror, Impossible], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    // ── What stays, what starts again ──────────────────────────────────────────────────

    [Fact]
    public async Task CountersAttachmentsTappedDamageAndSicknessStayAndNoEntryTriggerStarts()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]));
        var man = (Creature)game.Place(game.Alice, Impossible);
        var aura = (Permanent)game.Place(game.Alice, "Holy Strength");
        using (game.Game.EnterScope())
        {
            aura.AttachTo(man);
            man.Counters.Add(CounterType.PlusOnePlusOne, 2);
            man.Tap();
            man.MarkDamage(1);
        }
        var sick = man.HasSummoningSickness;
        var draws = game.Record<CardDrawnEvent>();
        var companion = (Permanent)game.Place(game.Bob, "Spirited Companion");

        await Activate(game, game.Alice, man, "2U", companion);

        man.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        man.Attachments.Should().Contain(aura);
        man.IsTapped.Should().BeTrue();
        man.Damage.Should().Be(1);
        man.HasSummoningSickness.Should().Be(sick);
        draws.Should().BeEmpty("becoming a copy is not entering (CR 707.4)");
        (man.GetEffectivePower(), man.GetEffectiveToughness()).Should().Be((4, 5), "1/1 base, +2/+2 counters, +1/+2 Aura");
    }

    /// <summary>CR 302.6: a land that becomes a creature is sick by how long its controller has had it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACreatureCopyOfALandThatJustCameCannotAttackOrTap(bool justCame)
    {
        using var game = new TestGame();
        var planet = justCame ? (Permanent)game.Enter(game.Alice, Planet) : (Permanent)game.Place(game.Alice, Planet);
        if (justCame) planet.Untap();
        var elves = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        game.SetTurn(game.Alice);

        await Activate(game, game.Alice, planet, "4U", elves);

        planet.HasSummoningSickness.Should().Be(justCame);
        var tap = EffectiveManaAbilities.For(planet, game.Services.Effects, game.Alice).Single();
        tap.ManaGenerated.Should().Be(ManaCost.Parse("G"), "the Elves' mana ability, not the land's (CR 707.2)");
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(planet, tap))).Should().Be(!justCame);
        planet.Abilities.OfType<ActivatedAbility>().Select(a => a.Definition?.ToString() ?? a.ToString()).Should().BeEmpty("the land's own ability is not copiable from it");
    }

    // ── The end of the turn ────────────────────────────────────────────────────────────

    /// <summary>CR 514.2: damage is removed and "until end of turn" ends at once, so damage that only the copy survives
    /// does not kill; a -1/-1 counter that only the copy survives does, just after.</summary>
    [Fact]
    public async Task DamageWearsOffAsTheCopyEndsButCountersDoNot()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]), new TestSeat(Deck: ["Island", "Island"]));
        var man = (Creature)game.Place(game.Alice, Impossible);
        var big = (Permanent)game.Place(game.Bob, "Craw Wurm");
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        await Activate(game, game.Alice, man, "2U", big);
        using (game.Game.EnterScope()) man.MarkDamage(3);
        game.CheckStateBasedActions();
        man.Zone.Should().Be(ZoneType.Battlefield);

        await game.RunTurnAsync(game.Alice);

        man.Zone.Should().Be(ZoneType.Battlefield, "damage wore off as the copy ended");
        (man.GetEffectivePower(), man.GetEffectiveToughness()).Should().Be((1, 4));

        await Activate(game, game.Alice, man, "2U", wall);
        using (game.Game.EnterScope()) man.Counters.Add(CounterType.MinusOneMinusOne, 5);
        game.CheckStateBasedActions();
        man.Zone.Should().Be(ZoneType.Battlefield, "a 0/8 Wall survives five -1/-1 counters; the 1/4 Man does not");
        await game.RunTurnAsync(game.Bob, 3);
        man.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 613.7, 514.2: the copy effect that applies later wins, and both end in the cleanup step.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLaterCopyWinsAndBothEnd(bool inResponse)
    {
        using var game = Table(2, Library);
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        var ability = Copying(mirror);
        game.AddMana(game.Alice, "4");
        // One after the other, the first copy has to leave it an ability: another Mirage Mirror (CR 707.2).
        var first = inResponse ? bear : (Permanent)game.Place(game.Bob, Mirror);

        (await game.ActivateAsync(game.Alice, ability, first)).Should().BeTrue();
        if (!inResponse) await game.ResolveAsync();
        (await game.ActivateAsync(game.Alice, inResponse ? ability : Copying(mirror), giant)).Should().BeTrue();
        await game.ResolveAsync();

        // In response the second resolves first, so the first is the later effect.
        game.Services.Effects.Compute(mirror).Name.Should().Be(inResponse ? "Grizzly Bears" : "Hill Giant");
        await game.RunTurnAsync(game.Alice);
        game.Services.Effects.Compute(mirror).Name.Should().Be(Mirror);
        mirror.IsEffectivelyCreature().Should().BeFalse();
    }

    // ── Targets and sources gone ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("leaves", 2)]
    [InlineData("control", 2)]
    [InlineData("concede", 4)]
    public async Task ATargetGoneOrIllegalAtResolutionCopiesNothing(string what, int seats)
    {
        using var game = Table(seats);
        var planet = (Permanent)game.Place(game.Alice, Planet);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        var theirs = (Permanent)game.Place(game.Game.PlayersAsSetUp[seats - 1], "Hill Giant");
        var source = what == "concede" ? mirror : planet;
        game.AddMana(game.Alice, what == "concede" ? "2" : "4U");
        (await game.ActivateAsync(game.Alice, Copying(source), what == "concede" ? theirs : bear)).Should().BeTrue();

        if (what == "leaves") game.Leave(bear, ZoneType.Graveyard);
        else if (what == "control") game.Services.Effects.Register(ControlEffects.Gain(bear, game.Bob));
        else _ = game.Game.ConcedeWhenNextChecked(game.Game.PlayersAsSetUp[seats - 1]);
        await game.ResolveAsync();

        game.Services.Effects.Compute(source).Name.Should().Be(what == "concede" ? Mirror : Planet);
    }

    [Fact]
    public async Task ASourceThatLeftAndReturnedIsANewPermanentAndStaysItself()
    {
        using var game = new TestGame();
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, Copying(mirror), bear)).Should().BeTrue();
        game.Leave(mirror, ZoneType.Graveyard);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(mirror, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);

        await game.ResolveAsync();

        game.Services.Effects.Compute(mirror).Name.Should().Be(Mirror);
    }

    // ── State-based actions on what the copy is ────────────────────────────────────────

    [Fact]
    public async Task ACopyWithNoToughnessAndACopyOfAnAuraGoToTheGraveyardAtOnce()
    {
        using var game = new TestGame();
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var strength = (Permanent)game.Place(game.Bob, "Holy Strength");
        using (game.Game.EnterScope()) strength.AttachTo(host);

        await Activate(game, game.Alice, mirror, "2", strength);

        mirror.Zone.Should().Be(ZoneType.Graveyard, "an Aura attached to nothing (CR 704.5m)");

        var planet = (Permanent)game.Place(game.Alice, Planet);
        var empty = (Permanent)game.Place(game.Alice, "Walking Ballista");
        using (game.Game.EnterScope()) empty.Counters.Add(CounterType.PlusOnePlusOne, 1);

        await Activate(game, game.Alice, planet, "4U", empty);

        planet.Zone.Should().Be(ZoneType.Graveyard, "a 0/0 copy has no counters of its own (CR 704.5f)");
        empty.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AnAuraThatEnchantsALandFallsOffTheCreatureTheLandBecomes()
    {
        using var game = new TestGame();
        var planet = (Permanent)game.Place(game.Alice, Planet);
        var growth = (Permanent)game.Place(game.Alice, "Wild Growth");
        using (game.Game.EnterScope()) growth.AttachTo(planet);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");

        await Activate(game, game.Alice, planet, "4U", bear);

        growth.Zone.Should().Be(ZoneType.Graveyard);
    }

    // ── Once a turn, commander, other faces ────────────────────────────────────────────

    /// <summary>The copied ability is a new ability of this permanent: its once-each-turn limit is its own (CR 602.5b).</summary>
    [Fact]
    public async Task ACopiedOnceATurnAbilityHasItsOwnUse()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island", "Island"]));
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        var once = CardDefinition.Creature("Once Fixture", "{1}", 2, 2)
            .WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}")), default,
                new EffectDef.Draw(new QuantityDef.Fixed(1)), TimingDef.OncePerTurn)).Build();
        var original = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(once, game.Alice));
        game.AddMana(game.Alice, "5");
        var first = original.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Alice, first)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Alice, first)).Should().BeFalse();

        (await game.ActivateAsync(game.Alice, Copying(mirror), original)).Should().BeTrue();
        await game.ResolveAsync();
        var copied = mirror.Abilities.OfType<ActivatedAbility>().Single();

        (await game.ActivateAsync(game.Alice, copied)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Alice, copied)).Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACommanderThatBecomesACopyStaysTheCommander(int seats)
    {
        var alice = new TestSeat(Commanders: [Impossible]);
        var other = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = seats == 4
            ? new TestGame(alice, other, other, format: GameFormat.Commander, dave: other)
            : new TestGame(alice, other, format: GameFormat.Commander);
        var man = (Permanent)game.CommandersOf(game.Alice).Single();
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(man, man.Zone, ZoneType.Battlefield, game.Alice);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        await Activate(game, game.Alice, man, "2U", bear);

        game.Game.Commanders.IsCommander((Card)man).Should().BeTrue("being a commander is not a copiable value (CR 903.3)");
        game.Services.Effects.Compute(man).Name.Should().Be(Impossible);
    }

    [Theory]
    [InlineData("face down")]
    [InlineData("transformed")]
    [InlineData("token")]
    public async Task AFaceDownADoubleFacedAndATokenPermanentAreCopiedByTheirCopiableValues(string kind)
    {
        using var game = new TestGame();
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        Permanent target;
        if (kind == "face down")
        {
            target = (Permanent)game.Place(game.Bob, "Hill Giant");
            using (game.Game.EnterScope()) target.MarkFaceDown();
        }
        else if (kind == "transformed")
        {
            target = (Permanent)game.Place(game.Bob, "Delver of Secrets");
            using (game.Game.EnterScope()) target.MdfcState!.Transform();
        }
        else
        {
            var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            target = TokenFactory.CreateCopies(bear, game.Bob).Single();
        }

        await Activate(game, game.Alice, mirror, "2", target);

        var actual = game.Services.Effects.Compute(mirror);
        var expected = game.Services.Effects.Compute(target);
        actual.Name.Should().Be(expected.Name);
        (mirror.GetEffectivePower(), mirror.GetEffectiveToughness()).Should()
            .Be(kind == "face down" ? (2, 2) : (target.GetEffectivePower(), target.GetEffectiveToughness()));
        mirror.IsToken.Should().BeFalse();
        mirror.IsFaceDown.Should().BeFalse();
    }

    // ── Bots ───────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABotCopiesOnlyWhereTheCopyFightsBetterAndOnlyOnce(int seats)
    {
        using var game = Table(seats);
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        mirror.ClearSummoningSickness();
        var ability = Copying(mirror);
        bool Worth(StepStateType step, Player? turn = null)
        {
            game.SetTurn(turn ?? game.Alice, step);
            return CopyActivationPolicy.WorthActivating(ability, game.Context(game.Alice));
        }

        game.Place(game.Bob, "Hill Giant");
        Worth(StepStateType.PreCombatMain).Should().BeFalse("it has no creature of its own to copy");
        var legend = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda");
        Worth(StepStateType.PreCombatMain).Should().BeFalse("a second legend would not stay (CR 704.5j)");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Worth(StepStateType.PreCombatMain).Should().BeTrue();
        Worth(StepStateType.End).Should().BeFalse("the copy would end before it did anything");
        Worth(StepStateType.DeclareAttackers, game.Bob).Should().BeTrue("to block");
        Worth(StepStateType.PreCombatMain, game.Bob).Should().BeFalse();

        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, ability, bear)).Should().BeTrue();
        CopyActivationPolicy.WorthActivating(ability, game.Context(game.Alice)).Should().BeFalse("one is on the stack");

        CopyActivationPolicy.WorthOfACopy(Effect(ability), bear, game.Alice)
            .Should().BeGreaterThan(CopyActivationPolicy.WorthOfACopy(Effect(ability), legend.Controller == game.Alice
                ? game.Players[1].Zones.Battlefield.GetCards().First() : legend, game.Alice)!.Value);
        static EffectDef Effect(ActivatedAbility a) => ((ActivatedAbilityDef)a.Definition!).Effect;
    }

    /// <summary>CR 708.2, 707.2: turned face down with the ability on the stack, it takes the copiable values and stays a
    /// nameless 2/2 until it is turned face up.</summary>
    [Fact]
    public async Task AFaceDownPermanentThatBecomesACopyShowsItOnlyFaceUp()
    {
        using var game = new TestGame();
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, Copying(mirror), giant)).Should().BeTrue();
        using (game.Game.EnterScope()) mirror.MarkFaceDown();

        await game.ResolveAsync();

        game.Services.Effects.Compute(mirror).Name.Should().BeEmpty();
        using (game.Game.EnterScope()) mirror.TurnFaceUp();
        game.Services.Effects.Compute(mirror).Name.Should().Be("Hill Giant");
    }

    /// <summary>CR 613.1a, 613.1f: an effect that takes all abilities takes the copied ones too, in either order.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LosingAllAbilitiesTakesTheCopiedAbilitiesToo(bool beforeItResolves)
    {
        using var game = new TestGame();
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        var sorcerer = (Permanent)game.Place(game.Bob, "Prodigal Sorcerer");
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, Copying(mirror), sorcerer)).Should().BeTrue();
        if (beforeItResolves) game.Services.Effects.Register(AbilityEffects.LoseAll(mirror));
        await game.ResolveAsync();
        if (!beforeItResolves) game.Services.Effects.Register(AbilityEffects.LoseAll(mirror));
        game.CheckStateBasedActions();

        game.Services.Effects.Compute(mirror).Name.Should().Be("Prodigal Sorcerer");
        mirror.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
    }

    /// <summary>CR 707.4, 702.155: a Saga it becomes did not enter, so no chapter is asked and none triggers.</summary>
    [Fact]
    public async Task ASagaItBecomesAsksForNoChapter()
    {
        using var game = new TestGame();
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        var war = (Permanent)game.Place(game.Bob, "The Elder Dragon War");

        await Activate(game, game.Alice, mirror, "2", war);
        game.CheckStateBasedActions();

        game.Services.Effects.Compute(mirror).Name.Should().Be("The Elder Dragon War");
        mirror.Counters.Count(CounterType.Lore).Should().Be(0);
        mirror.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.Count.Should().Be(0);
    }

    // ── Forks and saved games ──────────────────────────────────────────────────────────

    /// <summary>A fork carries no activated ability that is on the stack, for any card (a saved game does, below).</summary>
    [Fact]
    public async Task AForkAndAForkOfItKeepTheCopyAndEndItAlike()
    {
        using var game = Table(2, Library);
        var mirror = (Permanent)game.Place(game.Alice, Mirror);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await Activate(game, game.Alice, mirror, "2", bear);

        var first = Fork(game.Game);
        var second = Fork(first.Game);

        var there = (Permanent)first.State.CardMap[mirror.InstanceId];
        var again = (Permanent)second.State.CardMap[there.InstanceId];
        first.Game.Services.Effects.Compute(there).Name.Should().Be("Grizzly Bears");
        second.Game.Services.Effects.Compute(again).Name.Should().Be("Grizzly Bears");
        using (first.Driver.Open())
        {
            first.Driver.SetPosition(first.Game.Players[0], 1, StepStateType.PostCombatMain);
            await first.Driver.RunTurnAsync(first.Game.Players[0], 2);
        }
        first.Game.Services.Effects.Compute(there).Name.Should().Be(Mirror);
        game.Services.Effects.Compute(mirror).Name.Should().Be("Grizzly Bears", "the forks are their own games");
    }

    private const int Seed = 352985343;

    [Fact]
    public async Task SavedGamesReplayFromTheAbilityOnTheStackAndFromTheCopy()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var mirror = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Mirror);
        var ability = mirror.Abilities.OfType<ActivatedAbility>().Single();
        var bear = live.Seats.Skip(1).First().Zones.Battlefield.CardsView.Single();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == mirror.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt);
        prompt = await Answer(live, prompts, prompt, new ActivateAbilityCommand(mirror.InstanceId, ability.Id));
        while (live.LiveStack.Count == 0)
            prompt = await Answer(live, prompts, prompt, Ask(prompt, bear.InstanceId));
        var saved = new List<(string At, GameSnapshot Snapshot)> { ("stack", Save(live)) };
        while (live.LiveStack.Count > 0) prompt = await Answer(live, prompts, prompt);
        saved.Add(("copy", Save(live)));
        var expected = await Finish(live, prompts, prompt);

        foreach (var point in saved)
        {
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            using var replay = await GameFacade.FromSnapshot(point.Snapshot, Position,
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            (await Finish(replay, replayPrompts, restored)).Should().Be(expected, point.At);
        }
    }

    private static GameCommand Ask(PromptDto prompt, Guid target) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([target])
        : new ChooseManaCommand([]);

    private static GameSnapshot Save(GameFacade facade) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Battlefield: [Mirror, "Island", "Island"]), new Seat(Battlefield: ["Grizzly Bears"])).Facade;

    private static async Task<string> Finish(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var mirror = (Permanent)facade.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Mirror);
        var copied = false;
        // A copy has none of the Mirror's own abilities, so theirs coming back is the copy ending.
        for (var answered = 0; !copied || !mirror.Abilities.OfType<ActivatedAbility>().Any(); answered++)
        {
            answered.Should().BeLessThan(200, "the copy ends in this turn's cleanup step");
            copied |= !mirror.Abilities.OfType<ActivatedAbility>().Any();
            prompt = await Answer(facade, prompts, prompt);
        }
        return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt,
        GameCommand? answer = null)
    {
        answer ??= prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
            : SnapshotReplayTests.NextCommand(facade, prompt);
        await facade.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    // ── Helpers ────────────────────────────────────────────────────────────────────────

    private static readonly string[] Library = ["Island", "Island", "Island", "Island"];

    private static TestGame Table(int seats, string[]? deck = null)
    {
        var seat = deck is null ? new TestSeat() : new TestSeat(Deck: deck);
        return seats == 4 ? new TestGame(seat, seat, seat, dave: seat) : new TestGame(seat, seat);
    }

    private static ActivatedAbility Copying(Permanent source) => source.Abilities.OfType<ActivatedAbility>().Single(
        a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.BecomeCopy });

    private static async Task Activate(TestGame game, Player player, Permanent source, string mana, Permanent target)
    {
        game.AddMana(player, mana);
        (await game.ActivateAsync(player, Copying(source), target)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
