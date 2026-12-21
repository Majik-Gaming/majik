using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The adversarial games of the computed-count exile-and-play effect and the wordings its two families read.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class ExileTopForPlaySpellAdversarialTests(ITestOutputHelper output)
{
    private static readonly ExileTopForPlaySpellFamily Family = new();

    private static async Task<Card> CastCommune(TestGame game, int x)
    {
        var spell = game.Place(game.Alice, "Commune with Lava", ZoneType.Hand);
        game.AddMana(game.Alice, $"{x}RR");
        game.Script(game.Alice).QueueX(x);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
        return spell;
    }

    private static TestGame NewGame(int cards = 8, string[]? deck = null) => new(
        new TestSeat(Deck: (deck ?? ScenarioKit.Library).Take(cards).ToArray()), new TestSeat(Deck: ScenarioKit.Library),
        new TestSeat(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));

    private static bool Held(Card card, Player player) => ReferenceEquals(card.RuntimeExileCastAllowedCaster, player);

    // CR 305.2, 601.2: the land uses the land drop and the spells cost their mana.
    [Fact]
    public async Task Commune_ExilesLandAndSpellsInOneMove_AndEachIsPlayedUnderTheUsualRules()
    {
        using var game = NewGame(deck: ["Forest", "Grizzly Bears", "Lightning Bolt", .. ScenarioKit.Library]);
        game.SetTurn(game.Alice);
        var top = game.Alice.Zones.Library.GetCards().OfType<Card>().Take(3).ToList();
        var (forest, bears, bolt) = (top[0], top[1], top[2]);

        await CastCommune(game, 3);

        game.Alice.Zones.Exile.GetCards().Should().Contain([forest, bears, bolt]);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest))).Should().BeTrue();
        var second = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(second))).Should().BeFalse("the land drop is used");
        var cast = new PriorityAction.CastSpell(bears, [], AlternativeCost:
            new ExileCastAlternativeCost("from exile", bears.RuntimeExileCastCost!));
        (await game.ActAsync(game.Alice, cast)).Should().BeFalse("its mana cost is still to be paid");
        game.AddMana(game.Alice, "1G");
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Battlefield);
        Held(bolt, game.Alice).Should().BeTrue();
    }

    [Fact]
    public async Task XZero_ExilesNothing_AndTheSpellStillResolves()
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        var library = game.Alice.Zones.Library.GetCards().ToList();

        var spell = await CastCommune(game, 0);

        game.Alice.Zones.Library.GetCards().Should().Equal(library);
        game.Alice.Zones.Exile.GetCards().Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 704.5b needs a draw: exiling more than is there loses nothing.
    [Fact]
    public async Task XAboveTheLibrary_ExilesWhatIsThere_AndNobodyLoses()
    {
        using var game = NewGame(cards: 2);
        game.SetTurn(game.Alice);
        var both = game.Alice.Zones.Library.GetCards().ToList();

        await CastCommune(game, 5);
        game.CheckStateBasedActions();

        game.Alice.Zones.Exile.GetCards().Should().Equal(both);
        game.Alice.HasLost.Should().BeFalse();
    }

    // CR 514.2, 611.2a: through the next turn of yours, whatever the opponents do.
    [Fact]
    public async Task UntilTheEndOfYourNextTurn_SurvivesThreeOpponentsTurns()
    {
        using var game = NewGame(cards: 20);
        game.SetTurn(game.Alice);
        var top = game.Alice.Zones.Library.GetCards().OfType<Card>().Take(2).ToList();
        await CastCommune(game, 2);

        await game.BeginStepAsync(StepStateType.Cleanup);
        await game.RunTurnAsync(game.Bob, turn: 2);
        await game.RunTurnAsync(game.Carol, turn: 3);
        await game.RunTurnAsync(game.Players[3], turn: 4);
        top.Should().OnlyContain(c => Held(c, game.Alice));
        await game.RunTurnAsync(game.Alice, turn: 5);
        top.Should().NotContain(c => Held(c, game.Alice));
    }

    // CR 513.1: the first end step of yours that begins after the grant.
    [Theory]
    [InlineData("opponent's turn")]
    [InlineData("your main phase")]
    [InlineData("your end step")]
    public async Task UntilYourNextEndStep_EndsAtTheFirstEndStepOfYoursThatBeginsLater(string when)
    {
        using var game = NewGame(cards: 20);
        var definition = CardDefinition.Instant("Fixture Impulse", "{0}").Spell(_ => { },
            new EffectDef.ExileTopForPlay(1) { Expiry = ExilePlayExpiry.UntilYourNextEndStep });
        var spell = game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice), ZoneType.Hand);
        var top = (Card)game.Alice.Zones.Library.GetCards().First();
        game.SetTurn(when == "opponent's turn" ? game.Bob : game.Alice);
        if (when == "your end step") await game.BeginStepAsync(StepStateType.End);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        if (when == "your end step")
        {
            await game.BeginStepAsync(StepStateType.Cleanup);
            await game.RunTurnAsync(game.Bob, turn: 2);
        }
        else if (when == "opponent's turn")
        {
            await game.BeginStepAsync(StepStateType.End);
            await game.BeginStepAsync(StepStateType.Cleanup);
        }
        Held(top, game.Alice).Should().BeTrue("no end step of yours has begun since");
        game.SetTurn(game.Alice, turn: 5);
        await game.BeginStepAsync(StepStateType.End);
        Held(top, game.Alice).Should().BeFalse();
    }

    // CR 614.6: a move sent elsewhere gives no permission; the others keep theirs.
    [Fact]
    public async Task OneReplacedMove_GetsNoPermission_AndTheOthersKeepTheirs()
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        var top = game.Alice.Zones.Library.GetCards().OfType<Card>().Take(3).ToList();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.ToZone == ZoneType.Exile && intent.Card == top[1],
            (intent, _) => intent with { ToZone = ZoneType.Graveyard }, oneShot: true));

        await CastCommune(game, 3);

        top[1].Zone.Should().Be(ZoneType.Graveyard);
        top[1].RuntimeExileCastAllowedCaster.Should().BeNull();
        top[1].RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        new[] { top[0], top[2] }.Should().OnlyContain(c => c.Zone == ZoneType.Exile && Held(c, game.Alice));
    }

    // CR 400.7: a card that leaves exile and returns is a new object.
    [Fact]
    public async Task ACardThatLeavesExileAndReturns_HasNoPermission()
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        var top = (Card)game.Alice.Zones.Library.GetCards().First();
        await CastCommune(game, 1);

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(top, ZoneType.Exile, ZoneType.Hand, game.Alice);
            game.Services.Zones.MoveCard(top, ZoneType.Hand, ZoneType.Exile, game.Alice);
        }

        top.Zone.Should().Be(ZoneType.Exile);
        top.RuntimeExileCastAllowedCaster.Should().BeNull();
        top.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
    }

    // CR 116.2a, 307.1, 601.3: the permission says where from, never when, and only its holder has it.
    [Fact]
    public async Task ResolvedOnAnOpponentsTurn_OnlyTheInstantMayBePlayedNow_AndOnlyByItsController()
    {
        using var game = NewGame(deck: ["Forest", "Grizzly Bears", "Lightning Bolt", .. ScenarioKit.Library]);
        game.SetTurn(game.Bob);
        var top = game.Alice.Zones.Library.GetCards().OfType<Card>().Take(3).ToList();
        var (forest, bears, bolt) = (top[0], top[1], top[2]);
        await CastCommune(game, 3);
        PriorityAction FromExile(Card card) => new PriorityAction.CastSpell(card, [],
            AlternativeCost: new ExileCastAlternativeCost("from exile", card.RuntimeExileCastCost!));
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Bob).QueueTargets([game.Alice]);

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest))).Should().BeFalse("it is not her turn");
        game.AddMana(game.Alice, "1GR");
        (await game.ActAsync(game.Alice, FromExile(bears))).Should().BeFalse("a creature spell is cast at sorcery speed");
        game.AddMana(game.Bob, "R");
        (await game.ActAsync(game.Bob, FromExile(bolt))).Should().BeFalse("the permission is not his");
        (await game.ActAsync(game.Bob, new PriorityAction.PlayLand(forest))).Should().BeFalse("nor is the land");
        (await game.ActAsync(game.Alice, FromExile(bolt))).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(17);
        bolt.Zone.Should().Be(ZoneType.Graveyard);
        new[] { forest, bears }.Should().OnlyContain(c => c.Zone == ZoneType.Exile && Held(c, game.Alice));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task APrintedTwo_ExilesWhatAShortLibraryHas(int cards)
    {
        using var game = NewGame(cards);
        game.SetTurn(game.Alice);
        var library = game.Alice.Zones.Library.GetCards().OfType<Card>().ToList();
        var spell = game.Place(game.Alice, "Reckless Impulse", ZoneType.Hand);
        game.AddMana(game.Alice, "1R");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        library.Should().HaveCount(cards).And.OnlyContain(c => c.Zone == ZoneType.Exile && Held(c, game.Alice));
        game.Alice.Zones.Library.GetCards().Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.HasLost.Should().BeFalse("nothing was drawn (CR 704.5b)");
    }

    // CR 608.2h, 107.1b: any quantity is read as the spell resolves, and one below zero is zero.
    [Theory]
    [InlineData(false, false, 3)]
    [InlineData(false, true, 3)]
    [InlineData(true, false, 0)]
    public async Task AStatedQuantity_IsReadAsTheSpellResolves(bool negative, bool whereX, int exiled)
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        QuantityDef count = new QuantityDef.CountOf(new Affected.Each(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)));
        if (negative) count = new QuantityDef.Negated(count);
        EffectDef effect = whereX
            ? new EffectDef.WhereX(count, new EffectDef.ExileTopForPlay(QuantityDef.AnnouncedX))
            : new EffectDef.ExileTopForPlay(count);
        var definition = CardDefinition.Instant("Fixture Impulse", "{0}").Spell(_ => { }, effect);
        game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Grizzly Bears");
        var spell = game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice), ZoneType.Hand);
        var library = game.Alice.Zones.Library.GetCards().OfType<Card>().ToList();
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        game.Place(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();

        game.Alice.Zones.Exile.GetCards().Should().BeEquivalentTo(library.Take(exiled));
        game.Alice.Zones.Library.GetCards().Should().Equal(library.Skip(exiled));
    }

    /// <summary>The game is saved once the X cards are exiled and one of them has been played; the replay is there too.</summary>
    [Fact]
    public async Task CastingItAndPlayingAnExiledLand_SurvivesSaveAndReplay()
    {
        const int seed = 6835;
        GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Commune with Lava"], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"]),
            new Seat(), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var spell = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Commune with Lava");
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            Guid? played = null;
            var prompt = await Read(prompts.Reader);
            while (played is null)
            {
                var command = Next(prompt);
                if (command is PlayLandCommand land) played = land.LandInstanceId;
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }

            OneIsPlayedAndOneIsHeld(live, played.Value);
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position, _ => { }, stop.Token).WaitAsync(HangGuard.Bound);

            OneIsPlayedAndOneIsHeld(replay, played.Value);
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
                .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
        }
        finally
        {
            await stop.CancelAsync();
        }

        GameCommand Next(PromptDto prompt)
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) return new ChooseManaCommand([]);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseXCommand))) return new ChooseXCommand(2);
            if (prompt.PlayerId == live.Alice.Id && prompt.LegalActions is { } legal)
            {
                if (legal.CastableCardIds.Contains(spell.InstanceId)) return LiveTable.Cast(spell);
                var exiled = live.Alice.Zones.Exile.GetCards().Select(c => c.InstanceId).ToList();
                if (legal.PlayableLandIds.Where(exiled.Contains).ToList() is [var land, ..]) return new PlayLandCommand(land);
            }
            return SnapshotReplayTests.NextCommand(live, prompt);
        }

        static void OneIsPlayedAndOneIsHeld(GameFacade game, Guid land)
        {
            game.Alice.Zones.Battlefield.GetCards().Should().Contain(c => c.InstanceId == land);
            var left = game.Alice.Zones.Exile.GetCards().OfType<Card>().Should().ContainSingle("X was 2 and one was played").Which;
            Held(left, game.Alice).Should().BeTrue();
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    // Every pool sentence of the shape is read and printed back byte for byte, or refused.
    [Fact]
    public void EveryPoolSentenceOfTheShape_RoundTripsOrIsRefused()
    {
        var read = 0;
        foreach (var (card, lines) in FamilyCards.PoolLines())
        foreach (var line in lines)
        {
            if (Family.Read(card, line.RecordText) is not { } reading) continue;
            read++;
            Family.TryRender(reading).Should().Be(line.RecordText, card.Name);
            Family.Uncite(Family.Cite(reading), card).Should().Be(reading, card.Name);
        }
        output.WriteLine($"{read} paragraphs read");
        read.Should().BeGreaterThanOrEqualTo(4);
    }

    [Theory]
    [InlineData("Exile the top two cards of your library. You may cast those cards this turn.")]
    [InlineData("Exile the top two cards of your library. You may play those cards this turn, and mana of any type can be spent to cast them.")]
    [InlineData("Exile the top two cards of your library. You may play up to two of those cards this turn.")]
    [InlineData("Exile the top two cards of your library. You may play those cards until end of turn.")]
    [InlineData("Exile the top two cards of your library. You may play that card this turn.")]
    [InlineData("Exile the top card of your library. You may play those cards this turn.")]
    [InlineData("Exile the top one card of your library. You may play that card this turn.")]
    [InlineData("Exile the top two cards of target opponent's library. You may play those cards this turn.")]
    [InlineData("Exile the top two cards of your library. You may play those cards for as long as they remain exiled.")]
    [InlineData("Exile the top two cards of your library. You may play those cards this turn. Scry 1.")]
    public void AnAdjacentWordingIsNotRead(string text)
    {
        var card = new CardEntity { Name = "Host", TypeLine = "Instant", Layout = "normal", ManaCost = "{R}", OracleText = text };
        Family.Read(card, text).Should().BeNull();
    }

    [Fact]
    public void XIsReadOnlyWhereTheCostAnnouncesIt()
    {
        const string text = "Exile the top X cards of your library. Until the end of your next turn, you may play those cards.";
        CardEntity Host(string cost, string type) =>
            new() { Name = "Host", TypeLine = type, Layout = "normal", ManaCost = cost, OracleText = text };

        Family.Read(Host("{X}{R}", "Instant"), text).Should().NotBeNull();
        Family.Read(Host("{R}", "Instant"), text).Should().BeNull();
        Family.Read(Host("{X}{R}", "Enchantment"), text).Should().BeNull();
    }
}
