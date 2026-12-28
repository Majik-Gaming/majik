using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5773 (step 4 of #3819) — Magus of the Moon, Pinnacle Monk and Quantum
/// Riddler are built through the card build context, so a deck-built card has
/// all of its text. Real games, cards as a deck builds them.
/// </summary>
public sealed class ContextBuiltDeckCardsInAGameTests
{
    private const string Magus = "Magus of the Moon";
    private const string Monk = "Pinnacle Monk // Mystic Peak";
    private const string Riddler = "Quantum Riddler";

    private static readonly string[] Library = Enumerable.Repeat("Wastes", 12).ToArray();

    private static TestGame TwoSeats() => new(alice: new(Deck: Library), bob: new(Deck: Library));

    private static TestGame ThreeSeats() =>
        new(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static Card InHand(TestGame game, Player player, string name) => game.Place(player, name, ZoneType.Hand);

    private static async Task<Card> Cast(TestGame game, Player player, string name, string mana, params object[] targets)
    {
        var card = InHand(game, player, name);
        game.AddMana(player, mana);
        (await game.CastAsync(player, card, targets)).Should().BeTrue($"{name} is cast");
        await game.ResolveAsync();
        return card;
    }

    private static void Move(TestGame game, ICard card, ZoneType from, ZoneType to, Player controller)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, from, to, controller);
    }

    private static ContinuousEffect GiveControl(TestGame game, Permanent permanent, Player to)
    {
        using var scope = game.Game.EnterScope();
        var control = ControlEffects.Gain(permanent, to);
        game.Services.Effects.Register(control);
        return control;
    }

    private static void EndControl(TestGame game, ContinuousEffect control)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Effects.Unregister(control);
    }

    /// <summary>A token copy of <paramref name="original"/> under <paramref name="controller"/> (CR 707.2).</summary>
    private static async Task<Permanent> TokenCopy(TestGame game, Permanent original, Player controller)
    {
        var before = controller.Zones.Battlefield.GetCards().ToHashSet();
        game.PushSpell(controller, new Sorcery("Copy probe", "{0}"),
            new Effect("copy", async ctx => await TokenFactory.CreateCopiesAsync(original, ctx.Controller, ctx)));
        await game.ResolveAsync();
        return controller.Zones.Battlefield.GetCards().Where(c => !before.Contains(c)).OfType<Permanent>().Single();
    }

    /// <summary><paramref name="player"/> draws <paramref name="count"/> by a resolving effect.</summary>
    private static async Task Draw(TestGame game, Player player, int count)
    {
        game.PushSpell(player, new Sorcery("Draw probe", "{0}"),
            new Effect("draw", async ctx => await Fx.DrawCardsAsync(player, count, ctx)));
        await game.ResolveAsync();
    }

    /// <summary>A simulated copy of the game, as the bot's search makes one.</summary>
    private static SandboxGame Fork(TestGame game, ScriptedAgent? agent = null) => SandboxGame.From(game.Players,
        new GameRandom(1), _ => agent ?? new ScriptedAgent { PlainAnswers = true }, game.Services.Stack,
        game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static (int, int) Pt(ICard creature) => (((Creature)creature).Power, ((Creature)creature).Toughness);

    // ================================================================ Magus of the Moon (CR 305.7, 613.1d)

    private static void IsOnlyAMountain(TestGame game, Permanent land, Player controller)
    {
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Mountain).Should().BeTrue($"{land.Name} is a Mountain");
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Forest).Should().BeFalse();
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Island).Should().BeFalse();
        EffectiveManaAbilities.For(land, game.Services.Effects, controller)
            .Should().ContainSingle().Which.ManaGenerated.Red.Should().Be(1, "it taps only for red (CR 305.6)");
    }

    private static void IsAsPrinted(TestGame game, Permanent pool)
    {
        CurrentCharacteristics.HasSubtype(pool, CardSubtype.Island).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(pool, CardSubtype.Forest).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(pool, CardSubtype.Mountain).Should().BeFalse();
    }

    [Fact]
    [Validates(Magus, 1)]
    public async Task Magus_EveryNonbasicLandIsAMountain_OnlyWhileItIsThere_AtThreeSeats()
    {
        using var game = ThreeSeats();
        var own = Put(game, game.Alice, "Breeding Pool");
        var bobs = Put(game, game.Bob, "Breeding Pool");
        var vault = Put(game, game.Carol, "Mutavault");
        var island = Put(game, game.Carol, "Island");
        vault.Abilities.OfType<ActivatedAbility>().Should().NotBeEmpty();

        var magus = (Permanent)await Cast(game, game.Alice, Magus, "2R");

        IsOnlyAMountain(game, own, game.Alice);
        IsOnlyAMountain(game, bobs, game.Bob);
        IsOnlyAMountain(game, vault, game.Carol);
        vault.Abilities.OfType<ActivatedAbility>().Should().BeEmpty("its rules text abilities are lost (CR 305.7)");
        CurrentCharacteristics.HasSubtype(island, CardSubtype.Island).Should().BeTrue("a basic land is not nonbasic");
        CurrentCharacteristics.HasSubtype(island, CardSubtype.Mountain).Should().BeFalse();
        var later = (Permanent)game.Enter(game.Carol, "Breeding Pool");
        IsOnlyAMountain(game, later, game.Carol);

        game.Leave(magus, ZoneType.Graveyard);

        IsAsPrinted(game, own);
        IsAsPrinted(game, bobs);
        IsAsPrinted(game, later);
        vault.Abilities.OfType<ActivatedAbility>().Should().NotBeEmpty();
    }

    // Regression guard: passes with the factories from before #5773 too (this text was not lost).
    [Fact]
    public void Magus_InHandOrGraveyard_DoesNothing()
    {
        using var game = TwoSeats();
        var pool = Put(game, game.Bob, "Breeding Pool");

        InHand(game, game.Alice, Magus);
        game.Place(game.Alice, Magus, ZoneType.Graveyard);

        IsAsPrinted(game, pool);
    }

    [Fact]
    public void Magus_ThatLeftAndReturned_AppliesAgain()
    {
        using var game = TwoSeats();
        var pool = Put(game, game.Bob, "Breeding Pool");
        var magus = (Permanent)game.Enter(game.Alice, Magus);

        game.Leave(magus, ZoneType.Exile);
        IsAsPrinted(game, pool);
        Move(game, magus, ZoneType.Exile, ZoneType.Battlefield, game.Alice);

        IsOnlyAMountain(game, pool, game.Bob);
        game.Leave(magus, ZoneType.Hand);
        IsAsPrinted(game, pool);
    }

    [Fact]
    public void Magus_UnderAnotherController_StillApplies_AndEndsWhenItLeaves()
    {
        using var game = ThreeSeats();
        var pool = Put(game, game.Carol, "Breeding Pool");
        var magus = (Permanent)game.Enter(game.Alice, Magus);

        GiveControl(game, magus, game.Bob);
        magus.Controller.Should().Be(game.Bob);
        IsOnlyAMountain(game, pool, game.Carol);

        game.Leave(magus, ZoneType.Graveyard);
        IsAsPrinted(game, pool);
    }

    [Fact]
    public async Task Magus_ThatHasLostItsAbilities_StillMakesMountains()
    {
        using var game = TwoSeats();
        var pool = Put(game, game.Alice, "Breeding Pool");
        var magus = Put(game, game.Alice, Magus);

        await Cast(game, game.Bob, "Merfolk Trickster", "UU", magus);

        magus.Abilities.Should().BeEmpty("it lost all abilities until end of turn");
        IsOnlyAMountain(game, pool, game.Alice);
        var later = (Permanent)game.Enter(game.Bob, "Breeding Pool");
        IsOnlyAMountain(game, later, game.Bob);
    }

    [Fact]
    public async Task Magus_ATokenCopy_MakesMountains_AfterTheOriginalLeft_AndUntilItLeaves()
    {
        using var game = ThreeSeats();
        var pool = Put(game, game.Carol, "Breeding Pool");
        var magus = (Permanent)game.Enter(game.Alice, Magus);
        var copy = await TokenCopy(game, magus, game.Bob);

        game.Leave(magus, ZoneType.Exile);
        IsOnlyAMountain(game, pool, game.Carol);

        game.Leave(copy, ZoneType.Graveyard);
        IsAsPrinted(game, pool);
    }

    [Fact]
    public async Task Magus_ACloneOfIt_MakesMountains()
    {
        using var game = ThreeSeats();
        var pool = Put(game, game.Carol, "Breeding Pool");
        var magus = (Permanent)game.Enter(game.Alice, Magus);
        game.Script(game.Bob).QueueFromPile(magus);
        var clone = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        game.Services.Effects.Compute(clone).Name.Should().Be(Magus);

        game.Leave(magus, ZoneType.Exile);
        IsOnlyAMountain(game, pool, game.Carol);

        game.Leave(clone, ZoneType.Graveyard);
        IsAsPrinted(game, pool);
    }

    [Fact]
    public void Magus_InACopyOfTheGame_Applies_AndEndsWhenItLeavesThere()
    {
        using var game = TwoSeats();
        var pool = Put(game, game.Bob, "Breeding Pool");
        var magus = (Permanent)game.Enter(game.Alice, Magus);

        var fork = Fork(game);
        using (fork.Game.EnterScope())
        {
            var land = (Permanent)fork.State.CardMap[pool.InstanceId];
            CurrentCharacteristics.HasSubtype(land, CardSubtype.Mountain).Should().BeTrue();
            fork.Game.Services.Zones.MoveCard(fork.State.CardMap[magus.InstanceId],
                ZoneType.Battlefield, ZoneType.Exile, fork.State.PlayerFor(game.Alice));
            CurrentCharacteristics.HasSubtype(land, CardSubtype.Mountain).Should().BeFalse();
        }

        IsOnlyAMountain(game, pool, game.Bob);
    }

    [Fact]
    public void Magus_EnteringInACopyOfTheGame_Applies()
    {
        using var game = TwoSeats();
        var pool = Put(game, game.Bob, "Breeding Pool");
        var magus = InHand(game, game.Alice, Magus);

        var fork = Fork(game);
        using (fork.Game.EnterScope())
        {
            fork.Game.Services.Zones.MoveCard(fork.State.CardMap[magus.InstanceId],
                ZoneType.Hand, ZoneType.Battlefield, fork.State.PlayerFor(game.Alice));
            CurrentCharacteristics.HasSubtype(fork.State.CardMap[pool.InstanceId], CardSubtype.Mountain).Should().BeTrue();
        }
    }

    // ================================================================ Pinnacle Monk // Mystic Peak

    [Fact]
    [Validates(Monk, 1)]
    public async Task Monk_Prowess_ItsControllersNoncreatureSpells_UntilEndOfTurn()
    {
        using var game = ThreeSeats();
        var monk = Put(game, game.Alice, Monk);
        monk.Name.Should().Be("Pinnacle Monk");

        await Cast(game, game.Bob, "Lightning Bolt", "R", game.Carol);
        Pt(monk).Should().Be((2, 2), "an opponent's spell");
        await Cast(game, game.Alice, "Grizzly Bears", "1G");
        Pt(monk).Should().Be((2, 2), "a creature spell");

        await Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        Pt(monk).Should().Be((3, 3));
        await Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        Pt(monk).Should().Be((4, 4));

        await game.RunTurnAsync(game.Bob);
        Pt(monk).Should().Be((2, 2), "until end of turn (CR 514.2)");
    }

    private static void Graveyard(TestGame game, Player player, params string[] names)
    {
        foreach (var name in names) game.Place(player, name, ZoneType.Graveyard);
    }

    private static ICard InGraveyard(Player player, string name) =>
        player.Zones.Graveyard.GetCards().Single(c => c.Name == name);

    // Regression guard: passes with the factories from before #5773 too (this text was not lost).
    [Theory]
    [InlineData("Lightning Bolt")]
    [InlineData("Divination")]
    [Validates(Monk, 2)]
    public async Task Monk_Enters_ReturnsTheTargetInstantOrSorceryFromItsControllersGraveyard(string spell)
    {
        using var game = ThreeSeats();
        Graveyard(game, game.Alice, spell, "Grizzly Bears");
        Graveyard(game, game.Bob, "Opt");
        var wanted = InGraveyard(game.Alice, spell);

        await Cast(game, game.Alice, Monk, "3RR", wanted);

        wanted.Zone.Should().Be(ZoneType.Hand);
        InGraveyard(game.Alice, "Grizzly Bears").Zone.Should().Be(ZoneType.Graveyard);
        InGraveyard(game.Bob, "Opt").Zone.Should().Be(ZoneType.Graveyard);
    }

    // Regression guard: passes with the factories from before #5773 too (this text was not lost).
    [Fact]
    public async Task Monk_Enters_WithNoInstantOrSorceryOfItsControllers_ReturnsNothing()
    {
        using var game = TwoSeats();
        Graveyard(game, game.Alice, "Grizzly Bears");
        Graveyard(game, game.Bob, "Opt");

        await Cast(game, game.Alice, Monk, "3RR");

        game.Alice.Zones.Hand.Count.Should().Be(0);
        game.Bob.Zones.Hand.Count.Should().Be(0);
        InGraveyard(game.Bob, "Opt").Zone.Should().Be(ZoneType.Graveyard);
    }

    // Regression guard: passes with the factories from before #5773 too (this text was not lost).
    [Fact]
    public async Task Monk_ThatLeftBeforeItsTriggerResolved_StillReturnsTheCard()
    {
        using var game = TwoSeats();
        Graveyard(game, game.Alice, "Opt");
        var opt = InGraveyard(game.Alice, "Opt");
        game.Script(game.Alice).QueueTargets([opt]);
        var monk = game.Enter(game.Alice, Monk);
        game.Leave(monk, ZoneType.Exile);

        await game.ResolveAsync();

        opt.Zone.Should().Be(ZoneType.Hand, "the ability is independent of its source (CR 113.7a)");
    }

    [Fact]
    public async Task Monk_ThatReturned_IsANewObject_TriggersAgain_AndPumpsOnce()
    {
        using var game = TwoSeats();
        Graveyard(game, game.Alice, "Opt", "Divination");
        var monk = (Permanent)await Cast(game, game.Alice, Monk, "3RR", InGraveyard(game.Alice, "Opt"));
        await Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        Pt(monk).Should().Be((3, 3));

        game.Leave(monk, ZoneType.Exile);
        var divination = InGraveyard(game.Alice, "Divination");
        game.Script(game.Alice).QueueTargets([divination]);
        Move(game, monk, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        divination.Zone.Should().Be(ZoneType.Hand);
        Pt(monk).Should().Be((2, 2), "the pump was the old object's (CR 400.7)");
        await Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        Pt(monk).Should().Be((3, 3));
    }

    [Fact]
    public async Task Monk_UnderAnotherController_PumpsForThatPlayersSpells()
    {
        using var game = ThreeSeats();
        var monk = Put(game, game.Alice, Monk);
        GiveControl(game, monk, game.Bob);

        await Cast(game, game.Alice, "Lightning Bolt", "R", game.Carol);
        Pt(monk).Should().Be((2, 2), "its owner no longer controls it (CR 109.5)");
        await Cast(game, game.Bob, "Lightning Bolt", "R", game.Carol);
        Pt(monk).Should().Be((3, 3));
    }

    [Fact]
    public async Task Monk_ATokenCopy_ReturnsFromItsControllersGraveyard_AndPumpsOnce()
    {
        using var game = ThreeSeats();
        var monk = Put(game, game.Alice, Monk);
        Graveyard(game, game.Alice, "Opt");
        Graveyard(game, game.Bob, "Divination");
        var divination = InGraveyard(game.Bob, "Divination");
        game.Script(game.Bob).QueueTargets([divination]);

        var copy = await TokenCopy(game, monk, game.Bob);

        divination.Zone.Should().Be(ZoneType.Hand);
        InGraveyard(game.Alice, "Opt").Zone.Should().Be(ZoneType.Graveyard);
        await Cast(game, game.Bob, "Lightning Bolt", "R", game.Carol);
        Pt(copy).Should().Be((3, 3), "one prowess, not two (CR 707.2)");
        Pt(monk).Should().Be((2, 2));
    }

    [Fact]
    public async Task Monk_EnteringInACopyOfTheGame_ReturnsTheCard_AndHasProwess()
    {
        using var game = TwoSeats();
        Graveyard(game, game.Alice, "Opt");
        var opt = InGraveyard(game.Alice, "Opt");
        var monk = InHand(game, game.Alice, Monk);
        var bolt = InHand(game, game.Alice, "Lightning Bolt");

        var answers = new ScriptedAgent { PlainAnswers = true };
        var fork = Fork(game, answers);
        using (fork.Driver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
            var copied = (Creature)fork.State.CardMap[monk.InstanceId];
            answers.QueueTargets([fork.State.CardMap[opt.InstanceId]]);
            StartingMana.AddManaToPool(alice, Majik.Core.ValueObjects.ManaCost.Parse("3RRR"));
            (await fork.Driver.ActAsync(alice, new PriorityAction.CastSpell(copied, []))).Should().BeTrue();
            await fork.Driver.PriorityRoundAsync();
            fork.State.CardMap[opt.InstanceId].Zone.Should().Be(ZoneType.Hand);

            answers.QueueTargets([fork.State.PlayerFor(game.Bob)]);
            (await fork.Driver.ActAsync(alice, new PriorityAction.CastSpell(fork.State.CardMap[bolt.InstanceId], [])))
                .Should().BeTrue();
            await fork.Driver.PriorityRoundAsync();
            Pt(copied).Should().Be((3, 3));
        }

        opt.Zone.Should().Be(ZoneType.Graveyard, "the live game is untouched");
    }

    [Fact] // CR 702.108a: the copy has the triggered abilities in force (#5823).
    public async Task Monk_OnTheBattlefieldWhenTheGameIsCopied_HasProwessThere()
    {
        using var game = TwoSeats();
        var monk = Put(game, game.Alice, Monk);
        var bolt = InHand(game, game.Alice, "Lightning Bolt");

        var answers = new ScriptedAgent { PlainAnswers = true };
        var fork = Fork(game, answers);
        using (fork.Driver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            answers.QueueTargets([fork.State.PlayerFor(game.Bob)]);
            fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
            StartingMana.AddManaToPool(alice, Majik.Core.ValueObjects.ManaCost.Parse("R"));
            (await fork.Driver.ActAsync(alice, new PriorityAction.CastSpell(fork.State.CardMap[bolt.InstanceId], [])))
                .Should().BeTrue();
            await fork.Driver.PriorityRoundAsync();
            Pt(fork.State.CardMap[monk.InstanceId]).Should().Be((3, 3));
        }
    }

    // ================================================================ Quantum Riddler (CR 614.1a, 121.2a)

    [Fact]
    [Validates(Riddler, 3)]
    public async Task Riddler_WithOneOrFewerCardsInHand_DrawsOneMore_OnlyItsController_WhileItIsThere()
    {
        using var game = ThreeSeats();
        var riddler = Put(game, game.Alice, Riddler);

        await Draw(game, game.Alice, 1);
        game.Alice.Zones.Hand.Count.Should().Be(2, "an empty hand");

        await Draw(game, game.Alice, 1);
        game.Alice.Zones.Hand.Count.Should().Be(3, "two cards in hand: no more");

        await Draw(game, game.Bob, 1);
        await Draw(game, game.Carol, 1);
        game.Bob.Zones.Hand.Count.Should().Be(1, "only its controller (CR 109.5)");
        game.Carol.Zones.Hand.Count.Should().Be(1);

        game.Leave(riddler, ZoneType.Graveyard);
        foreach (var card in game.Alice.Zones.Hand.GetCards().ToList()) Move(game, card, ZoneType.Hand, ZoneType.Exile, game.Alice);
        await Draw(game, game.Alice, 1);
        game.Alice.Zones.Hand.Count.Should().Be(1, "it left the battlefield");
    }

    [Fact]
    public async Task Riddler_OneCardInHand_AndSeveralDrawn_AddsOneToTheInstruction()
    {
        using var game = TwoSeats();
        Put(game, game.Alice, Riddler);
        InHand(game, game.Alice, "Wastes");

        await Draw(game, game.Alice, 3);

        game.Alice.Zones.Hand.Count.Should().Be(5, "three plus one, once (CR 121.2a)");
    }

    [Fact]
    public async Task Riddler_TheDrawStep_DrawsTwo()
    {
        using var game = TwoSeats();
        Put(game, game.Alice, Riddler);

        await game.RunTurnAsync(game.Alice);

        game.Alice.Zones.Hand.Count.Should().Be(2);
    }

    // (2, 3) is a regression guard: it passes with the factories from before #5773 too. (0, 2) needs the
    // draw replacement as well.
    [Theory]
    [InlineData(0, 2)]
    [InlineData(2, 3)]
    [Validates(Riddler, 2)]
    public async Task Riddler_Enters_DrawsACard(int held, int after)
    {
        using var game = TwoSeats();
        for (var i = 0; i < held; i++) InHand(game, game.Alice, "Wastes");

        game.Enter(game.Alice, Riddler);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(after);
    }

    [Fact]
    public async Task Riddler_TwoOfThem_EachAddOne()
    {
        using var game = TwoSeats();
        Put(game, game.Alice, Riddler);
        Put(game, game.Alice, Riddler);

        await Draw(game, game.Alice, 1);

        game.Alice.Zones.Hand.Count.Should().Be(3, "each replacement applies once (CR 616.1)");
    }

    [Fact]
    public async Task Riddler_ThatLeftAndReturned_AppliesOnceAgain()
    {
        using var game = TwoSeats();
        var riddler = Put(game, game.Alice, Riddler);
        game.Leave(riddler, ZoneType.Exile);
        Move(game, riddler, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();
        foreach (var card in game.Alice.Zones.Hand.GetCards().ToList()) Move(game, card, ZoneType.Hand, ZoneType.Exile, game.Alice);

        await Draw(game, game.Alice, 1);

        game.Alice.Zones.Hand.Count.Should().Be(2);
    }

    [Fact]
    public async Task Riddler_UnderAnotherController_ReadsThatPlayersDrawsAndHand()
    {
        using var game = ThreeSeats();
        var riddler = Put(game, game.Alice, Riddler);
        var control = GiveControl(game, riddler, game.Bob);

        await Draw(game, game.Alice, 1);
        game.Alice.Zones.Hand.Count.Should().Be(1, "its owner no longer controls it");
        await Draw(game, game.Bob, 1);
        game.Bob.Zones.Hand.Count.Should().Be(2);

        EndControl(game, control);
        await Draw(game, game.Alice, 1);
        game.Alice.Zones.Hand.Count.Should().Be(3, "one card in hand, and it is Alice's again");
    }

    [Fact]
    public async Task Riddler_ATokenCopy_AddsForItsOwnController()
    {
        using var game = ThreeSeats();
        var riddler = Put(game, game.Alice, Riddler);
        var copy = await TokenCopy(game, riddler, game.Bob);
        game.Bob.Zones.Hand.Count.Should().Be(2, "the copy's enters ability draws, with the copy's own replacement");
        foreach (var card in game.Bob.Zones.Hand.GetCards().ToList()) Move(game, card, ZoneType.Hand, ZoneType.Exile, game.Bob);
        game.Leave(riddler, ZoneType.Exile);

        await Draw(game, game.Alice, 1);
        await Draw(game, game.Bob, 1);
        game.Alice.Zones.Hand.Count.Should().Be(1, "the original left");
        game.Bob.Zones.Hand.Count.Should().Be(2);

        game.Leave(copy, ZoneType.Graveyard);
        foreach (var card in game.Bob.Zones.Hand.GetCards().ToList()) Move(game, card, ZoneType.Hand, ZoneType.Exile, game.Bob);
        await Draw(game, game.Bob, 1);
        game.Bob.Zones.Hand.Count.Should().Be(1);
    }

    [Fact]
    public async Task Riddler_ACloneOfIt_AddsForItsOwnController()
    {
        using var game = ThreeSeats();
        var riddler = Put(game, game.Alice, Riddler);
        game.Script(game.Bob).QueueFromPile(riddler);
        var clone = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        game.Services.Effects.Compute(clone).Name.Should().Be(Riddler);
        await game.ResolveAsync();
        foreach (var card in game.Bob.Zones.Hand.GetCards().ToList()) Move(game, card, ZoneType.Hand, ZoneType.Exile, game.Bob);
        game.Leave(riddler, ZoneType.Exile);

        await Draw(game, game.Bob, 1);

        game.Bob.Zones.Hand.Count.Should().Be(2);
    }

    [Fact]
    public async Task Riddler_ThatHasLostItsAbilities_AddsNothing_UntilItHasThemAgain()
    {
        using var game = TwoSeats();
        var riddler = Put(game, game.Alice, Riddler);
        await Cast(game, game.Bob, "Merfolk Trickster", "UU", riddler);

        await Draw(game, game.Alice, 1);
        game.Alice.Zones.Hand.Count.Should().Be(1, "it lost all abilities until end of turn (CR 613.1f)");

        await game.RunTurnAsync(game.Bob);
        await Draw(game, game.Alice, 1);
        game.Alice.Zones.Hand.Count.Should().Be(3, "one card in hand, and it has its ability again");
    }

    [Fact]
    public void Riddler_OnTheBattlefieldWhenTheGameIsCopied_AddsThere()
    {
        using var game = TwoSeats();
        Put(game, game.Alice, Riddler);

        var fork = Fork(game);
        using (fork.Game.EnterScope())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            Fx.DrawCardsForTests(alice, 1);
            alice.Zones.Hand.Count.Should().Be(2);
        }
    }

    [Fact]
    public void Riddler_EnteringInACopyOfTheGame_AddsThere()
    {
        using var game = TwoSeats();
        var riddler = InHand(game, game.Alice, Riddler);

        var fork = Fork(game);
        using (fork.Game.EnterScope())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            fork.Game.Services.Zones.MoveCard(fork.State.CardMap[riddler.InstanceId],
                ZoneType.Hand, ZoneType.Battlefield, alice);
            Fx.DrawCardsForTests(alice, 1);
            alice.Zones.Hand.Count.Should().Be(2);
        }
    }
}
