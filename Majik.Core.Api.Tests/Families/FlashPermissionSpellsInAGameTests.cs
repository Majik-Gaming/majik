using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// What a flash permission reads (CR 601.3b, 609.4, 702.8a): the spell as it is proposed, from every zone its controller
/// may cast it from and whatever it costs, and what then becomes of an Omen cast that way (CR 720.3d) on each way off
/// the stack.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class FlashPermissionSpellsInAGameTests
{
    private const string Whirlwing = "Whirlwing Stormbrood // Dynamic Soar";
    private const string Hypersonic = "Hypersonic Dragon";
    private const string Shimmer = "Shimmer Myr";
    private const string Blur = "Blur of Heroism";
    private const string Vivien = "Vivien, Champion of the Wilds";
    private const string Plenty = "9WWUUBBRRRRGGG";

    private static TestGame NewGame(int seats = 2, GameFormat format = GameFormat.Modern)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains", "Plains"],
            Commanders: format == GameFormat.Commander ? ["Lathliss, Dragon Queen"] : null);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null, format: format);
    }

    private static void LastOpponentsUpkeep(TestGame game) =>
        game.SetTurn(game.Players[^1], StepStateType.Upkeep, turn: game.Players.Count);

    /// <summary>The ways the priority offer lists for the card, with the engine's own costs.</summary>
    private static List<CastOption> Offers(TestGame game, Player player, ICard card)
    {
        var context = game.Context(player);
        var legal = PriorityLegalActions.Build(context).CastOptions!
            .Where(option => option.CardInstanceId == card.InstanceId).Select(option => option.Id).ToHashSet();
        return CastOptions.Candidates(player, context)
            .Where(option => option.Card.InstanceId == card.InstanceId && legal.Contains(option.Id)).ToList();
    }

    private static async Task<bool> Take(TestGame game, Player player, ICard card, CastOption way, params object[] targets)
    {
        foreach (var target in targets) game.Script(player).QueueTargets([target]);
        return await game.ActAsync(player, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Alternative,
            AdditionalCosts: way.Additional, MdfcBackFace: way.BackFace));
    }

    private static CastOption SoarOf(TestGame game, Player player, ICard card) =>
        Offers(game, player, card).Single(option => option.Alternative is AdventureAlternativeCost);

    // CR 118.9, 601.3b, 720.3a, 720.3d: the player with the permission casts either face for its own cost, and both only
    // while Whirlwing permits sorcery spells or the face has its own flash.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task UnderAPricedPermission_TheSoarHasTheTiming_AndGoesToItsOwnersLibrary(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var mine = (Permanent)game.Place(you, "Grizzly Bears");
        var card = (Card)game.Place(game.Bob, Whirlwing, ZoneType.Exile);
        ExilePlayPermission.Grant(card, you, PermittedCastPrice.ItsManaCost);
        LastOpponentsUpkeep(game);
        game.AddMana(you, "2G");
        Offers(game, you, card).Should().BeEmpty("the inset is a sorcery and the front costs {4}{U}");
        var source = (Permanent)game.Place(you, Whirlwing);

        var soar = SoarOf(game, you, card);
        CastOptions.Braces(soar.ManaCost).Should().Be("{2}{G}");
        Offers(game, game.Bob, card).Should().BeEmpty("the permission is Alice's");
        game.Leave(source, ZoneType.Graveyard);
        (await Take(game, you, card, soar, mine)).Should().BeFalse("the source left");
        game.Place(you, Whirlwing);
        (await Take(game, you, card, SoarOf(game, you, card), mine)).Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();

        mine.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
        card.Zone.Should().Be(ZoneType.Library);
        game.Bob.Zones.Library.GetCards().Should().ContainSingle(c => c.InstanceId == card.InstanceId);
        you.Zones.Library.GetCards().Should().NotContain(card);
    }

    [Fact]
    public async Task UnderAPricedPermission_TheFrontIsCastByItsOwnFlash()
    {
        using var game = NewGame();
        var card = (Card)game.Place(game.Bob, Whirlwing, ZoneType.Exile);
        ExilePlayPermission.Grant(card, game.Alice, PermittedCastPrice.ItsManaCost);
        game.Place(game.Alice, "Grizzly Bears");
        LastOpponentsUpkeep(game);
        game.AddMana(game.Alice, "4UGG");

        var front = Offers(game, game.Alice, card).Should().ContainSingle("the Soar is a sorcery").Subject;
        CastOptions.Braces(front.ManaCost).Should().Be("{4}{U}");
        (await Take(game, game.Alice, card, front)).Should().BeTrue();
        await game.ResolveAsync();

        ((Permanent)card).Controller.Should().BeSameAs(game.Alice);
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 601.3, 702.34a: the graveyard, by the card's own flashback.
    [Fact]
    public async Task AFlashbackSorcery_IsCastFromTheGraveyard()
    {
        using var game = NewGame();
        var looting = game.Place(game.Alice, "Faithless Looting", ZoneType.Graveyard);
        LastOpponentsUpkeep(game);
        game.AddMana(game.Alice, "2R");
        Offers(game, game.Alice, looting).Should().BeEmpty();
        game.Place(game.Alice, Hypersonic);

        (await Take(game, game.Alice, looting, Offers(game, game.Alice, looting).Should().ContainSingle().Subject)).Should().BeTrue();
        await game.ResolveAsync();

        looting.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 601.3: the top of the library, under a permission to cast from there.
    [Fact]
    public async Task ASorceryOnTopOfTheLibrary_IsCastFromThere()
    {
        using var game = new TestGame();
        var top = game.Place(game.Alice, "Divination", ZoneType.Library);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Plains", ZoneType.Library);
        using (game.Game.EnterScope()) LibraryTopPlayPermissions.AddGrant(new object(), game.Alice, TopPlayFilter.Any);
        LastOpponentsUpkeep(game);
        game.AddMana(game.Alice, "2U");
        Offers(game, game.Alice, top).Should().BeEmpty();
        game.Place(game.Alice, Hypersonic);

        (await Take(game, game.Alice, top, Offers(game, game.Alice, top).Should().ContainSingle().Subject)).Should().BeTrue();
        await game.ResolveAsync();

        top.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 903.8: the command zone.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADragonCommander_IsCastFromTheCommandZone(int seats)
    {
        using var game = NewGame(seats, GameFormat.Commander);
        var commander = game.CommandersOf(game.Alice).Single();
        LastOpponentsUpkeep(game);
        game.AddMana(game.Alice, "4RR");
        Offers(game, game.Alice, commander).Should().BeEmpty();
        game.Place(game.Alice, Whirlwing);

        (await Take(game, game.Alice, commander, Offers(game, game.Alice, commander).Should().ContainSingle().Subject))
            .Should().BeTrue();
        await game.ResolveAsync();

        commander.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 702.73a: a changeling is every creature type in every zone.
    [Theory]
    [InlineData(Whirlwing)]
    [InlineData(Blur)]
    [InlineData(Shimmer)]
    public async Task AChangelingArtifactCreature_IsASpellOfEachPermission(string source)
    {
        using var game = NewGame();
        var changeling = game.Place(game.Alice, "Universal Automaton", ZoneType.Hand);
        LastOpponentsUpkeep(game);
        game.AddMana(game.Alice, "1");
        YevaInAGameTests.Offered(game, game.Alice, changeling).Should().BeFalse();
        game.Place(game.Alice, source);

        YevaInAGameTests.Offered(game, game.Alice, changeling).Should().BeTrue();
        (await game.CastAsync(game.Alice, changeling)).Should().BeTrue();
    }

    // CR 708.2a, 708.4: a face-down spell is a creature with no subtype, so neither a Dragon nor an artifact spell.
    [Theory]
    [InlineData(Whirlwing, "Brimstone Dragon")]
    [InlineData(Blur, "The Whizzer, Classic Speedster")]
    [InlineData(Shimmer, "Stonework Puma")]
    public async Task AFaceDownSpell_HasNoneOfItsCardsQualities(string source, string name)
    {
        using var game = NewGame();
        var you = game.Alice;
        var card = (Permanent)game.Place(you, name, ZoneType.Hand);
        var binding = game.Place(you, "Canyon Lurkers", ZoneType.Exile).Abilities.OfType<FaceDownCastAbility>().Single();
        card.AddAbility(binding.Definition.CreateAbility(card, you));
        game.Place(you, source);
        game.SetTurn(you);
        game.AddMana(you, Plenty);
        var morph = Offers(game, you, card).Single(option => option.Kind == CastOptions.MorphKind);
        LastOpponentsUpkeep(game);
        game.AddMana(you, Plenty);

        Offers(game, you, card).Select(option => option.Kind).Should().Equal(CastOptions.NormalKind);
        (await Take(game, you, card, morph)).Should().BeFalse();
        card.Zone.Should().Be(ZoneType.Hand);
        (await game.CastAsync(you, card)).Should().BeTrue();
    }

    // CR 611.3a, 613.1f, 708.2a: the permission is there exactly while the source has the ability.
    [Theory]
    [InlineData(Whirlwing, "Rampant Growth")]
    [InlineData(Hypersonic, "Rampant Growth")]
    [InlineData(Blur, "The Whizzer, Classic Speedster")]
    [InlineData(Shimmer, "Mind Stone")]
    [InlineData(Vivien, "Grizzly Bears")]
    public async Task ThePermissionEndsAtOnce_WithTheAbilityOrTheSource(string source, string spell)
    {
        using var game = NewGame(3);
        var you = game.Alice;
        var held = game.Place(you, spell, ZoneType.Hand);
        var permanent = (Permanent)game.Place(you, source);
        LastOpponentsUpkeep(game);
        game.AddMana(you, Plenty);
        YevaInAGameTests.Offered(game, you, held).Should().BeTrue();

        var loss = AbilityEffects.LoseAll(permanent);
        game.Services.Effects.Register(loss);
        YevaInAGameTests.Offered(game, you, held).Should().BeFalse();
        (await game.CastAsync(you, held)).Should().BeFalse();
        game.Services.Effects.Unregister(loss);
        permanent.MarkFaceDown();
        YevaInAGameTests.Offered(game, you, held).Should().BeFalse();
        permanent.TurnFaceUp();
        YevaInAGameTests.Offered(game, you, held).Should().BeTrue();
        game.Leave(permanent, ZoneType.Hand);
        YevaInAGameTests.Offered(game, you, held).Should().BeFalse();
        (await game.CastAsync(you, held)).Should().BeFalse();
    }

    // CR 109.5: "you may cast" is the player casting, whoever owns the card.
    [Theory]
    [InlineData(Hypersonic, "Divination")]
    [InlineData(Blur, "The Whizzer, Classic Speedster")]
    [InlineData(Shimmer, "Mind Stone")]
    [InlineData(Vivien, "Grizzly Bears")]
    public async Task ThePermissionIsForTheCaster_NotTheOwner(string source, string spell)
    {
        using var game = NewGame(3);
        var theirs = (Card)game.Place(game.Bob, spell, ZoneType.Exile);
        ExilePlayPermission.Grant(theirs, game.Alice, PermittedCastPrice.ItsManaCost);
        var yours = (Card)game.Place(game.Alice, spell, ZoneType.Exile);
        ExilePlayPermission.Grant(yours, game.Carol, PermittedCastPrice.ItsManaCost);
        LastOpponentsUpkeep(game);
        game.AddMana(game.Alice, Plenty);
        game.AddMana(game.Carol, Plenty);
        Offers(game, game.Alice, theirs).Should().BeEmpty();
        game.Place(game.Alice, source);

        Offers(game, game.Carol, yours).Should().BeEmpty("Carol does not control the source");
        (await Take(game, game.Alice, theirs, Offers(game, game.Alice, theirs).Should().ContainSingle().Subject)).Should().BeTrue();
    }

    private static async Task<(Card Soar, Permanent Bear)> SoarOnTheStack(TestGame game)
    {
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var soar = (Card)game.Place(game.Alice, Whirlwing, ZoneType.Hand);
        game.AddMana(game.Alice, "2G");
        (await Take(game, game.Alice, soar, SoarOf(game, game.Alice, soar), bear)).Should().BeTrue();
        return (soar, bear);
    }

    // CR 608.2b, 701.6a, 720.3d: only a resolving Omen is shuffled in.
    [Theory]
    [InlineData("Counterspell", ZoneType.Graveyard)]
    [InlineData("Remand", ZoneType.Hand)]
    [InlineData("Murder", ZoneType.Graveyard)]
    public async Task ASoarThatDoesNotResolve_IsNotShuffledIn(string answer, ZoneType expected)
    {
        using var game = NewGame();
        var (soar, bear) = await SoarOnTheStack(game);
        var shuffles = game.Record<LibraryShuffledEvent>();
        var response = game.Place(game.Bob, answer, ZoneType.Hand);
        game.AddMana(game.Bob, "2UUBB");
        object target = answer == "Murder" ? bear : game.Services.Stack.Top!;

        (await game.CastAsync(game.Bob, response, target)).Should().BeTrue();
        await game.ResolveAsync();

        soar.Zone.Should().Be(expected);
        soar.ShuffleIntoLibraryOnResolution.Should().BeFalse();
        shuffles.Should().BeEmpty();
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    // CR 707.10, 720.3c, 720.3d: the copy moves no card.
    [Fact]
    public async Task ACopyOfTheSoar_PutsItsCounters_AndOnlyTheCardIsShuffledIn()
    {
        using var game = NewGame();
        var (soar, bear) = await SoarOnTheStack(game);
        var shuffles = game.Record<LibraryShuffledEvent>();
        var twincast = game.Place(game.Alice, "Twincast", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");

        (await game.CastAsync(game.Alice, twincast, game.Services.Stack.Top!)).Should().BeTrue();
        game.Script(game.Alice).QueueTargets([bear]);
        await game.ResolveAsync();

        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(6);
        soar.Zone.Should().Be(ZoneType.Library);
        shuffles.Should().ContainSingle();
    }

    // CR 614.16, 616.1: each replacement applies once to the one placement, in either order.
    [Fact]
    public async Task TwoReplacementsOfTheCounters_EachApplyOnceToTheWholePlacement()
    {
        using var game = NewGame();
        game.Place(game.Alice, "Hardened Scales");
        game.Place(game.Alice, "Doubling Season");
        var (_, bear) = await SoarOnTheStack(game);

        await game.ResolveAsync();

        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().BeOneOf(7, 8);
    }

    [Fact]
    public void AFork_HasThePermissionOfItsOwnSource()
    {
        using var game = NewGame(3);
        var source = (Permanent)game.Place(game.Alice, Whirlwing);
        var held = game.Place(game.Alice, "Rampant Growth", ZoneType.Hand);
        var bear = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        LastOpponentsUpkeep(game);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        game.Leave(source, ZoneType.Graveyard);
        using var open = fork.Driver.Open();
        var alice = fork.State.PlayerFor(game.Alice);
        bool Timed(ICard live) => TimingRules.CanCastAtInstantSpeed(fork.State.CardMap[live.InstanceId], alice);

        Timed(held).Should().BeTrue("the live game's source left, not the fork's");
        Timed(bear).Should().BeFalse();
        var copy = fork.State.CardMap[source.InstanceId];
        fork.Game.Services.Zones.MoveCard(copy, ZoneType.Battlefield, ZoneType.Graveyard, alice);
        Timed(held).Should().BeFalse();
    }

    // The seat takes the offered Soar on an opponent's turn, and the saved game has the same creature and library.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ASeatCastsTheSoarOnAnOpponentsTurn_AndTheSavedGameReplaysIt(int seats)
    {
        LiveTable Position()
        {
            var you = new Seat(Hand: [Whirlwing], Battlefield: [Whirlwing, "Grizzly Bears", "Forest", "Forest", "Forest"]);
            var table = seats switch
            {
                2 => LiveTable.Create(you, new Seat()),
                3 => LiveTable.Create(you, new Seat(), new Seat()),
                _ => LiveTable.Create(you, new Seat(), new Seat(), new Seat()),
            };
            table.KeepOpeningHands = true;
            return table;
        }

        var table = Position();
        using var live = table.Facade;
        var soar = table.In(table.Alice, ZoneType.Hand, "Whirlwing Stormbrood");
        var bear = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(bear.InstanceId);
        GameSnapshot? onStack = null;
        await table.RunAsync(prompt =>
        {
            if (soar.Zone == ZoneType.Stack) onStack ??= live.SaveSnapshot();
            return soar.Zone == ZoneType.Hand && !table.AliceTurn
                && prompt.LegalActions?.CastOptions?.SingleOrDefault(option => option.CardInstanceId == soar.InstanceId
                    && option.Kind == CastOptions.AdventureKind) is { } way
                ? new CastSpellCommand(soar.InstanceId, [], null, null, way.Id) : null;
        }, firstPlayerSlot: 1);

        table.Problems.Should().BeEmpty();
        onStack.Should().NotBeNull("the Soar was cast on an opponent's turn");
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!,
            () => Position().Facade).WaitAsync(HangGuard.Bound);
        replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == "Grizzly Bears")
            .Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
        replay.Alice.Zones.Library.GetCards().Select(c => c.Name)
            .Should().Equal(table.Alice.Zones.Library.GetCards().Select(c => c.Name));
    }
}
