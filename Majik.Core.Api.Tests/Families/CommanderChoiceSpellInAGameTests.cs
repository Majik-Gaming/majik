using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Will of the Temur (#350731739 slice D): "Choose one. If you control a commander as you cast this spell, you may
/// choose both instead." — a 4/4 Dragon flying token copy of target permanent (CR 707.9b), then a target player draws the
/// caster's greatest mana value among permanents (CR 109.5, 202.3, 608.2c).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(CommanderChoiceSpellFamily.FamilyName)]
public sealed class CommanderChoiceSpellInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly Majik.Core.CardText.WholeLineFamily Family =
        FamilyRegistry.LineFamily(CommanderChoiceSpellFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame { get; } = CardLineGame.OfCard(
        new CommanderChoiceSpellInAGameTests().EveryCard_DoesBothModesWithACommander);

    private const string Will = "Will of the Temur";
    private const string Commander = "Isamaru, Hound of Konda";
    private const string Mana = "CCCCCU";
    private const int Seed = 350731739;
    private const int Token = 0;
    private const int Draw = 1;

    private static TestSeat Seat(params string[] commanders) =>
        new(Deck: Enumerable.Repeat("Forest", 30).ToArray(), Commanders: commanders.Length == 0 ? [Commander] : commanders);

    private static TestGame Game(int seats = 2, params string[] commanders) => new(
        Seat(commanders), Seat(commanders), seats > 2 ? Seat(commanders) : null,
        format: GameFormat.Commander, dave: seats > 3 ? Seat(commanders) : null);

    private static Permanent CommanderOf(TestGame game, Player player) => (Permanent)game.CommandersOf(player)[0];

    private static void ControlCommander(TestGame game, Player? controller = null) =>
        game.Place(controller ?? game.Alice, CommanderOf(game, controller ?? game.Alice));

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static async Task<Card> Cast(TestGame game, int[] modes, params object[] targets)
    {
        var spell = game.Place(game.Alice, Will, ZoneType.Hand);
        game.AddMana(game.Alice, Mana);
        // With a commander the question allows two modes; without one it is a single mode (CR 700.2).
        if (game.Alice.Zones.Battlefield.GetCards().Any(game.CommandersOf(game.Alice).Concat(game.CommandersOf(game.Bob)).Contains))
            game.Script(game.Alice).QueueModes(modes);
        else game.Script(game.Alice).QueueMode(modes[0]);
        game.SetTurn(game.Alice);
        (await game.CastAsync(game.Alice, spell, targets)).Should().BeTrue(
            string.Join("; ", game.Script(game.Alice).ActionsReversed));
        return spell;
    }

    private static async Task<Card> Play(TestGame game, int[] modes, params object[] targets)
    {
        var spell = await Cast(game, modes, targets);
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        return spell;
    }

    private static IReadOnlyList<Permanent> Tokens(TestGame game, Player? player = null) =>
        (player ?? game.Alice).Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken).ToList();

    private static Permanent OnlyToken(TestGame game, Player? player = null) => Tokens(game, player).Single();

    private static void ShouldBeADragon(Permanent token)
    {
        CurrentCharacteristics.HasType(token, CardType.Creature).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(token, CardSubtype.Dragon).Should().BeTrue();
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((4, 4));
        token.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    private static int Held(Player player) => player.Zones.Hand.Count;

    // ---- the header ----

    [Fact]
    [Validates(Will, 1, 1)]
    [Validates(Will, 1, 2)]
    public async Task WithACommander_BothModes_TheTokenIsMadeFirstAndCountsForTheDraw()
    {
        using var game = Game();
        ControlCommander(game);
        var dragon = Put(game, game.Bob, "Shivan Dragon");

        await Play(game, [Token, Draw], dragon, game.Alice);

        var token = OnlyToken(game);
        token.Name.Should().Be("Shivan Dragon");
        token.Controller.Should().BeSameAs(game.Alice, "the caster gets the token (CR 111.2)");
        ShouldBeADragon(token);
        // Without the token the greatest mana value Alice has is Isamaru's 1.
        Held(game.Alice).Should().Be(6);
    }

    [Fact]
    [Validates(Will, 1, 1)]
    public async Task WithoutACommander_OneModeOnly()
    {
        using var game = Game();
        var bear = Put(game, game.Alice, "Grizzly Bears");

        await Play(game, [Token], bear);

        ShouldBeADragon(OnlyToken(game));
        Held(game.Alice).Should().Be(0);
    }

    [Fact]
    [Validates(Will, 1, 2)]
    public async Task APartnerCommanderCounts()
    {
        using var game = Game(2, "Sakashima of a Thousand Faces", "Kraum, Ludevic's Opus");
        game.Place(game.Alice, (Permanent)game.CommandersOf(game.Alice)[1]);
        var relic = Put(game, game.Alice, "Loxodon Warhammer");

        await Play(game, [Token, Draw], relic, game.Alice);

        Tokens(game).Should().HaveCount(1);
        Held(game.Alice).Should().Be(5);
    }

    [Fact]
    [Validates(Will, 1, 2)]
    public async Task ACommanderAnotherPlayerOwns_ButTheCasterControls_Counts()
    {
        using var game = Game();
        game.Place(game.Alice, (Permanent)game.CommandersOf(game.Bob)[0]);

        await Play(game, [Token, Draw], CommanderOf(game, game.Bob), game.Alice);

        Tokens(game).Should().HaveCount(0, "the copy of a legend the caster controls falls to the legend rule");
        Held(game.Alice).Should().Be(1);
    }

    // ---- mode 1: what a token copy is ----

    [Theory]
    [InlineData("Forest", CardType.Land)]
    [InlineData("Sol Ring", CardType.Artifact)]
    [InlineData("Ghostly Prison", CardType.Enchantment)]
    [InlineData("Loxodon Warhammer", CardType.Artifact)]
    [Validates(Will, 1, 1)]
    public async Task ANoncreatureKeepsItsTypesAndIsAlsoADragonCreature(string name, CardType kept)
    {
        using var game = Game();
        var source = Put(game, game.Alice, name);

        await Play(game, [Token], source);

        var token = OnlyToken(game);
        CurrentCharacteristics.HasType(token, kept).Should().BeTrue();
        ShouldBeADragon(token);
        token.Name.Should().Be(name);
    }

    [Fact]
    [Validates(Will, 1, 1)]
    public async Task ATokenOfANoncreatureAttacksAndBlocksOnALaterTurn()
    {
        using var game = Game();
        var ring = Put(game, game.Alice, "Sol Ring");
        await Play(game, [Token], ring);
        var token = OnlyToken(game);

        // It has just entered, so it may block now and attack only on a later turn of its controller (CR 302.6).
        var bear = Put(game, game.Bob, "Grizzly Bears");
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(bear, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new BlockerDeclaration(token, bear)]));
        await game.RunTurnAsync(game.Bob, turn: 2);

        bear.Zone.Should().Be(ZoneType.Graveyard, "the token blocks (CR 509.1a)");

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(token, game.Bob)]));
        await game.RunTurnAsync(game.Alice, turn: 3);

        game.Bob.LifeTotal.Should().Be(36, "the 4/4 attacks (CR 508.1a)");
    }

    [Fact]
    [Validates(Will, 1, 1)]
    public async Task APlaneswalkerEntersWithItsLoyaltyAndSurvives()
    {
        using var game = Game();
        var jace = (Planeswalker)Put(game, game.Bob, "Jace Beleren");

        await Play(game, [Token], jace);

        var token = OnlyToken(game);
        token.Counters.Count(CounterType.Loyalty).Should().Be(3);
        token.Zone.Should().Be(ZoneType.Battlefield);
        ShouldBeADragon(token);
    }

    [Fact]
    [Validates(Will, 1, 1)]
    public async Task ACharacteristicDefiningPowerIsNotCopied()
    {
        using var game = Game();
        var goyf = Put(game, game.Bob, "Tarmogoyf");

        await Play(game, [Token], goyf);

        ShouldBeADragon(OnlyToken(game));
    }

    [Fact]
    [Validates(Will, 1, 1)]
    public async Task ALegendaryPermanentYouControlMeetsTheLegendRule()
    {
        using var game = Game();
        var isamaru = Put(game, game.Alice, Commander);

        await Play(game, [Token], isamaru);

        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == Commander).Should().Be(1);
    }

    [Fact]
    [Validates(Will, 1, 1)]
    [Validates(Will, 1, 2)]
    public async Task AnAuraTargetMakesNoToken_AndTheDrawStillHappens()
    {
        using var game = Game();
        ControlCommander(game);
        var bear = Put(game, game.Bob, "Grizzly Bears");
        var pacifism = Put(game, game.Alice, "Pacifism");
        pacifism.AttachTo(bear);

        await Play(game, [Token, Draw], pacifism, game.Alice);

        Tokens(game).Should().BeEmpty("a creature Aura can enchant nothing (CR 303.4d, 303.4g)");
        Held(game.Alice).Should().Be(2);
    }

    [Fact]
    [Validates(Will, 1, 1)]
    public async Task AFaceDownPermanentGivesItsFaceDownValues()
    {
        using var game = Game();
        Permanent? manifested;
        game.Place(game.Bob, "Shivan Dragon", ZoneType.Library);
        using (game.Game.EnterScope()) manifested = ManifestEffect.Resolve(game.Bob, game.Services.Zones);
        var faceDown = (Permanent)manifested!;

        await Play(game, [Token], faceDown);

        var token = OnlyToken(game);
        ShouldBeADragon(token);
        // Only the face-down values: nothing of the card under it (CR 708.2a). Its display name is "Token".
        CardColors.GetColors(token).Should().BeEmpty();
        token.ManaCostValue.TotalValue.Should().Be(0);
    }

    [Fact]
    [Validates(Will, 1, 1)]
    public async Task ATransformedPermanentGivesTheFaceThatIsUp()
    {
        using var game = Game();
        var delver = (Creature)Put(game, game.Bob, "Delver of Secrets");
        using (game.Game.EnterScope()) delver.MdfcState!.Transform();

        await Play(game, [Token], delver);

        var token = OnlyToken(game);
        token.Name.Should().Be("Insectile Aberration");
        ShouldBeADragon(token);
        Majik.Core.Rules.SpellManaValue.Of(token).Should().Be(0, "a copy of a back face has mana value 0 (CR 202.3b)");
    }

    [Fact]
    [Validates(Will, 1, 1)]
    public async Task ATokenDoublerMakesTwoWithTheExceptions()
    {
        using var game = Game();
        Put(game, game.Alice, "Anointed Procession");
        var bear = Put(game, game.Alice, "Grizzly Bears");

        await Play(game, [Token], bear);

        Tokens(game).Should().HaveCount(2);
        foreach (var token in Tokens(game)) ShouldBeADragon(token);
    }

    [Fact]
    [Validates(Will, 1, 1)]
    public async Task ACopyOfTheTokenKeepsTheExceptions()
    {
        using var game = Game();
        var ring = Put(game, game.Alice, "Sol Ring");
        await Play(game, [Token], ring);

        await Play(game, [Token], OnlyToken(game));

        Tokens(game).Should().HaveCount(2);
        foreach (var token in Tokens(game))
        {
            ShouldBeADragon(token);
            CurrentCharacteristics.HasType(token, CardType.Artifact).Should().BeTrue();
        }
    }

    [Fact]
    [Validates(Will, 1, 1)]
    public async Task TheSourcesEntryTriggerHappensForTheToken()
    {
        using var game = Game();
        var omens = Put(game, game.Alice, "Wall of Omens");

        await Play(game, [Token], omens);

        Held(game.Alice).Should().Be(1, "the token enters, and its trigger draws (CR 707.5)");
    }

    [Fact]
    public async Task ATargetThatChangesControllerIsStillCopied_AndTheTokenOutlivesIt()
    {
        using var game = Game(3);
        var dragon = Put(game, game.Bob, "Shivan Dragon");
        await Cast(game, [Token], dragon);
        dragon.ChangeController(game.Carol);

        await game.ResolveAsync();
        game.Leave(dragon, ZoneType.Exile);
        game.CheckStateBasedActions();

        var token = OnlyToken(game);
        token.Controller.Should().BeSameAs(game.Alice);
        ShouldBeADragon(token);
    }

    [Fact]
    public async Task ATokenThatAnotherPlayerControlsDoesNotCountForTheCaster()
    {
        using var game = Game();
        var dragon = Put(game, game.Bob, "Shivan Dragon");
        await Play(game, [Token], dragon);
        OnlyToken(game).ChangeController(game.Bob);
        Put(game, game.Alice, "Grizzly Bears");

        await Play(game, [Draw], game.Alice);

        Held(game.Alice).Should().Be(2, "only permanents the caster controls count (CR 109.5)");
    }

    // The copiable values are those of what the target copies, and not of an animation (CR 707.2).
    [Fact]
    public async Task ACopyIsCopiedAsWhatItCopies()
    {
        using var game = Game();
        ControlCommander(game);
        var ring = Put(game, game.Bob, "Sol Ring");
        var dragon = Put(game, game.Bob, "Shivan Dragon");
        await Play(game, [Token], ring);
        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(game.Services.Effects, ring, dragon);

        await Play(game, [Token, Draw], ring, game.Alice);

        Tokens(game).Select(token => token.Name).Should().BeEquivalentTo("Sol Ring", "Shivan Dragon");
        Held(game.Alice).Should().Be(6);
    }

    [Fact]
    public async Task ATokenOfABackFaceHasNoManaValueToCount()
    {
        using var game = Game();
        var delver = (Creature)Put(game, game.Bob, "Delver of Secrets");
        using (game.Game.EnterScope()) delver.MdfcState!.Transform();
        await Play(game, [Token], delver);
        ShouldBeADragon(OnlyToken(game));

        await Play(game, [Draw], game.Alice);

        Held(game.Alice).Should().Be(0, "a copy of a back face has mana value 0 (CR 202.3b), though the original has 1");
    }

    [Fact]
    public async Task ATokenThatEntersWithACounterHasIt()
    {
        using var game = Game();
        var worker = (Permanent)await game.EnterAsync(game.Bob, "Arcbound Worker");

        await Play(game, [Token], worker);

        var token = OnlyToken(game);
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((5, 5), "modular 1 applies as it enters (CR 707.5)");
    }

    // A commander is a card, so a token copy of one is not a commander (CR 903.3): one mode only.
    [Fact]
    public async Task ATokenCopyOfACommanderIsNoCommander()
    {
        using var game = Game();
        game.Place(game.Bob, CommanderOf(game, game.Bob));
        await Play(game, [Token], CommanderOf(game, game.Bob));
        OnlyToken(game).Name.Should().Be(Commander);

        // The single-mode question is asked: a question that allowed two would find no answer in the script.
        await Play(game, [Draw], game.Alice);

        Held(game.Alice).Should().Be(1);
    }

    [Theory]
    [InlineData("Troll Ascetic", Token)]
    [InlineData("Leyline of Sanctity", Draw)]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseOption), typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task AHexproofPermanentOrPlayerIsNoTarget(string name, int mode)
    {
        using var game = Game();
        var shield = Put(game, game.Bob, name);
        var spell = game.Place(game.Alice, Will, ZoneType.Hand);
        game.AddMana(game.Alice, Mana);
        game.Script(game.Alice).QueueMode(mode);
        game.SetTurn(game.Alice);

        (await game.CastAsync(game.Alice, spell, mode == Token ? shield : game.Bob)).Should().BeFalse("CR 702.11b, 702.11c");

        spell.Zone.Should().Be(ZoneType.Hand);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    // ---- mode 2: the draw ----

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [Validates(Will, 1, 2)]
    public async Task AnOpponentDrawsTheCastersNumber(int seats)
    {
        using var game = Game(seats);
        var last = game.Players[^1];
        Put(game, game.Alice, "Loxodon Warhammer");
        Put(game, last, "Shivan Dragon");

        await Play(game, [Draw], last);

        Held(last).Should().Be(3, "the number is the caster's (CR 109.5)");
        Held(game.Alice).Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Forest")]
    [Validates(Will, 1, 2)]
    public async Task NothingWithAManaValue_DrawsNothing(string permanent)
    {
        using var game = Game();
        if (permanent.Length > 0) Put(game, game.Alice, permanent);
        var drawn = game.Record<CardDrawnEvent>();

        await Play(game, [Draw], game.Alice);

        drawn.Should().BeEmpty();
        game.Alice.HasLost.Should().BeFalse();
    }

    [Fact]
    [Validates(Will, 1, 2)]
    public async Task AnXInACostCountsAsZero()
    {
        using var game = Game();
        Put(game, game.Alice, "Chalice of the Void");
        Put(game, game.Alice, "Grizzly Bears");

        await Play(game, [Draw], game.Alice);

        Held(game.Alice).Should().Be(2);
    }

    [Fact]
    [Validates(Will, 1, 2)]
    public async Task ADrawLimitStopsAfterTheFirstCard()
    {
        using var game = Game();
        Put(game, game.Bob, "Spirit of the Labyrinth");
        Put(game, game.Alice, "Loxodon Warhammer");

        await Play(game, [Draw], game.Alice);

        Held(game.Alice).Should().Be(1);
    }

    [Fact]
    [Validates(Will, 1, 2)]
    public async Task ALibraryTooSmallLosesAtTheNextCheck()
    {
        using var game = Game();
        Put(game, game.Alice, "Loxodon Warhammer");
        foreach (var card in game.Bob.Zones.Library.GetCards().Skip(1).ToList())
            game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Exile, game.Bob);

        await Play(game, [Draw], game.Bob);

        Held(game.Bob).Should().Be(1);
        game.Bob.HasLost.Should().BeTrue();
    }

    [Fact]
    [Validates(Will, 1, 2)]
    public async Task ADrawReplacementAppliesToEachCard()
    {
        using var game = Game();
        Put(game, game.Alice, "Loxodon Warhammer");
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        game.Script(game.Alice).QueueYesNo(true);
        var library = game.Alice.Zones.Library.Count;

        await Play(game, [Draw], game.Alice);

        // The first of the three draws is dredged (CR 702.52a, 121.6b); the other two are made.
        imp.Zone.Should().Be(ZoneType.Hand);
        Held(game.Alice).Should().Be(3);
        game.Alice.Zones.Library.Count.Should().Be(library - 5 - 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Validates(Will, 1, 2)]
    public async Task AnotherPlayersCard_ItsCasterIsAskedAboutTheirCommanderAndCountsTheirPermanents(bool casterHasTheCommander)
    {
        using var game = Game();
        ControlCommander(game, casterHasTheCommander ? game.Alice : game.Bob);
        Put(game, game.Alice, "Loxodon Warhammer");
        var spell = game.Place(game.Bob, Will, ZoneType.Exile);
        spell.GrantRuntimeExileCast(game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        if (casterHasTheCommander) game.Script(game.Alice).QueueModes(Draw);
        else game.Script(game.Alice).QueueMode(Draw);
        game.Script(game.Alice).QueueTargets([game.Alice]);
        game.SetTurn(game.Alice);
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, game.Context().TurnNumber)
            .Single(permitted => permitted.Card == spell).Cost;

        var cast = await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: way));
        cast.Should().BeTrue(string.Join("; ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();

        Held(game.Alice).Should().Be(3);
    }

    // ---- targets that go ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIllegalTargetLeavesTheOtherMode_BothIllegalDoesNotResolve(bool bothGone)
    {
        using var game = Game(3);
        ControlCommander(game);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        var spell = await Cast(game, [Token, Draw], bear, game.Bob);
        game.Leave(bear, ZoneType.Hand);
        if (bothGone)
            using (game.Game.EnterScope()) game.Game.Leave(game.Bob, LeaveReason.Conceded);

        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        Tokens(game).Should().BeEmpty("its target is gone (CR 608.2b)");
        Held(game.Bob).Should().Be(bothGone ? 0 : 1, "the draw is the caster's commander's mana value");
    }

    [Fact]
    [Validates(Will, 1, 1)]
    [Validates(Will, 1, 2)]
    public async Task ATargetPlayerWhoConcedesDrawsNothing_AndTheTokenIsStillMade()
    {
        using var game = Game(3);
        ControlCommander(game);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        await Cast(game, [Token, Draw], bear, game.Bob);
        using (game.Game.EnterScope()) game.Game.Leave(game.Bob, LeaveReason.Conceded);

        await game.ResolveAsync();

        Tokens(game).Should().HaveCount(1);
        Held(game.Bob).Should().Be(0);
    }

    // ---- a copy of the spell ----

    [Fact]
    [Validates(Will, 1, 1)]
    [Validates(Will, 1, 2)]
    public async Task ACopyHasTheSameModes_AndCountsItsControllersPermanents()
    {
        using var game = Game();
        ControlCommander(game);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        await Cast(game, [Token, Draw], bear, game.Alice);
        var original = game.Services.Stack.Top!;
        var copier = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        Put(game, game.Bob, "Loxodon Warhammer");
        (await game.CastAsync(game.Bob, copier, original)).Should().BeTrue(
            string.Join("; ", game.Script(game.Bob).ActionsReversed));
        // The copy's targets are kept (CR 707.10c).
        game.Script(game.Bob).QueueTargets([bear]);
        game.Script(game.Bob).QueueTargets([game.Alice]);
        await game.ResolveAsync();

        Tokens(game, game.Bob).Should().HaveCount(1, "the copy's controller gets its token");
        Tokens(game, game.Alice).Should().HaveCount(1);
        // The copy resolves first: Alice draws the Warhammer's 3, then Alice's own 2.
        Held(game.Alice).Should().Be(5);
    }

    // ---- forks, saves and bots ----

    [Fact]
    public async Task AForkWithTheSpellOnTheStackResolvesItTheSameWay()
    {
        using var game = Game();
        ControlCommander(game);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        await Cast(game, [Token, Draw], bear, game.Alice);
        var fork = SandboxGame.From(game.Players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();

        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();

        var alice = fork.Game.PlayersAsSetUp[0];
        alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsToken).Should().Be(1);
        alice.Zones.Hand.Count.Should().Be(2);
        Tokens(game).Should().BeEmpty("the main game is unchanged");
        Held(game.Alice).Should().Be(0);
    }

    // A game copied while the second card is being drawn has the token and the first card, and does not finish the
    // instruction (as for every spell already resolving). Playing it on changes nothing in the live game.
    [Fact]
    public async Task AForkTakenBetweenTheDrawsHasWhatHappenedSoFar_AndSharesNothingWithTheLiveGame()
    {
        using var game = Game();
        ControlCommander(game);
        var relic = Put(game, game.Alice, "Loxodon Warhammer");
        game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        await Cast(game, [Token, Draw], relic, game.Alice);
        var library = game.Alice.Zones.Library.Count;
        var asked = 0;
        SandboxGame? fork = null;
        string? before = null;
        game.Script(game.Alice).OtherOptionalAnswer = () =>
        {
            if (++asked != 2) return false;
            before = Fingerprint(game.Game);
            fork = SandboxGame.From(game.Players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            Fingerprint(game.Game).Should().Be(before, "copying the game changes nothing in it");
            return false;
        };

        await game.ResolveAsync();

        asked.Should().Be(3, "each draw may be dredged (CR 121.2, 702.52a)");
        Held(game.Alice).Should().Be(3);
        var alice = fork!.State.PlayerFor(game.Alice);
        alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(p => p.IsToken);
        (alice.Zones.Hand.Count, alice.Zones.Library.Count).Should().Be((1, library - 1));

        var after = Fingerprint(game.Game);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        ShouldBeADragon(alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken));
        Fingerprint(game.Game).Should().Be(after);
    }

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    [Fact]
    public async Task ASaveWithTheSpellOnTheStack_ReplaysToTheSameGame()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var live = Position();
        using var disposed = live;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var offer = await Next(prompts);
        while (!(offer.ExpectedKinds.Contains(nameof(CastSpellCommand)) && offer.PlayerId == live.Alice.Id
                 && live.CurrentPhase == StateMachine.StepStateType.PreCombatMain))
            offer = await Answer(live, prompts, offer, SnapshotReplayTests.NextCommand(live, offer));
        var will = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == Will);
        offer = await Answer(live, prompts, offer, new CastSpellCommand(will.InstanceId, [], null, null));
        while (live.LiveStack.IsEmpty)
            offer = await Answer(live, prompts, offer, offer.ExpectedKinds.Contains(nameof(ChoiceCommand))
                ? new ChoiceCommand("PickN", offer.ChoiceOptions!.Select(o => o.Id).ToArray())
                : offer.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                    ? new ChooseTargetsCommand([offer.Candidates is { Count: > 0 } cards
                        ? cards[0].InstanceId : offer.PlayerCandidates![0].Id])
                    : offer.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                        ? new ChooseManaCommand(live.Alice.Zones.Battlefield.GetCards()
                            .Where(c => c.Name == "Island").Select(c => c.InstanceId).ToArray())
                        : SnapshotReplayTests.NextCommand(live, offer));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayed = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayed.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayed);
        while (replayed.Reader.TryRead(out var newer)) restored = newer;

        (await Resolve(replay, replayed, restored)).Should().Be(await Resolve(live, prompts, offer));

        static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto offer)
        {
            while (!game.LiveStack.IsEmpty)
                offer = await Answer(game, prompts, offer, new PassPriorityCommand());
            game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsToken).Should().Be(1);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static GameFacade Position()
    {
        var facade = LiveTable.CreateCommander(new Seat(Wastes: 20), Commander, new Seat(Wastes: 20), Commander).Facade;
        using var scope = facade.Game.EnterScope();
        var alice = facade.Alice;
        facade.Game.Place(alice, (Card)facade.Game.CommanderCardsOf(alice).Single(), ZoneType.Battlefield);
        facade.Game.Place(alice, facade.Game.CreateCard(alice, "Grizzly Bears"), ZoneType.Battlefield);
        for (var i = 0; i < 6; i++)
            facade.Game.Place(alice, facade.Game.CreateCard(alice, "Island"), ZoneType.Battlefield);
        facade.Game.Place(alice, facade.Game.CreateCard(alice, Will), ZoneType.Hand);
        return facade;
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABotCastsItLegally_AndDoesNotGiveAnOpponentTheCards(int seats)
    {
        using var game = Game(seats);
        ControlCommander(game);
        Put(game, game.Alice, "Loxodon Warhammer");
        Put(game, game.Bob, "Shivan Dragon");
        var spell = game.Place(game.Alice, Will, ZoneType.Hand);
        game.AddMana(game.Alice, Mana);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false)));
        game.SetTurn(game.Alice);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        foreach (var other in game.Players.Skip(1)) Held(other).Should().Be(0);
        (Tokens(game).Count + Held(game.Alice)).Should().BeGreaterThan(0);
    }

    // ---- the family ----

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_DoesBothModesWithACommander(string name)
    {
        if (name == CommanderChoiceRedrawInAGameTests.Will)
        {
            await CommanderChoiceRedrawInAGameTests.Play(2);
            return;
        }

        using var game = CommanderChoiceRedrawInAGameTests.NewGame(2);
        ControlCommander(game);
        var relic = Put(game, game.Alice, "Loxodon Warhammer");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, Mana);
        game.Script(game.Alice).QueueModes(Token, Draw);
        game.SetTurn(game.Alice);

        (await game.CastAsync(game.Alice, spell, relic, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();

        ShouldBeADragon(OnlyToken(game));
        Held(game.Alice).Should().Be(3);
    }

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame() =>
        Family.PlayedCards().Should().BeEquivalentTo([Will, CommanderChoiceRedrawInAGameTests.Will]);
}
