using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardData.Adventures;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Spells;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

/// <summary>
/// An adventurer-layout card built from a definition whose inset has a spell (CR 716, 721): both casts are
/// offered, the inset is the spell on the stack, an Omen is shuffled into its owner's library as it resolves
/// and an Adventure is exiled.
/// </summary>
public sealed class OmenInsetInAGameTests
{
    private static readonly string[] Library =
        ["Forest", "Island", "Mountain", "Swamp", "Plains", "Grizzly Bears", "Llanowar Elves", "Shock"];

    private static TestGame NewGame(bool threeSeats = false, GameFormat format = GameFormat.Modern)
    {
        var seat = new TestSeat(Deck: Library,
            Commanders: format == GameFormat.Commander ? ["Isamaru, Hound of Konda"] : null);
        return new(seat, seat, threeSeats ? seat : null, format: format);
    }

    /// <summary>A resolving effect of <paramref name="player"/>'s casts the inset of <paramref name="card"/>
    /// without paying its mana cost (CR 608.2g), which only the inset's mana value allows.</summary>
    private static async Task CastInsetByAnEffect(TestGame game, Player player, Card card)
    {
        var effect = Majik.Core.Abilities.Effect.WithContext("cast the inset", async resolution =>
            await resolution.Game!.CastWhileResolving!(player, card, EffectCast.WithoutPaying(3), resolution.Ct));
        game.PushSpell(player, game.Game.CreateCard(player, "Lightning Bolt"), effect);
        await game.ResolveAsync();
    }

    private static SpellDef Draw => new(default, new EffectDef.Draw(QuantityDef.Of(1)));

    private static FaceDef Creature(string name = "Test Drake", string cost = "{4}{U}") => new(
        new PrintedFace(name, cost, Seq.Of(CardType.Creature), Seq.Of(CardSubtype.Dragon), default, 3, 3), default);

    private static FaceDef Inset(CardSubtype kind, SpellDef spell, string cost = "{1}{G}",
        CardType type = CardType.Sorcery, string name = "Test Gust") =>
        new(new PrintedFace(name, cost, Seq.Of(type), Seq.Of(kind), default), default, spell);

    private static CardDefinition Card2(FaceDef front, FaceDef inset) =>
        new($"{front.Printed.Name} // {inset.Printed.Name}", Layout.Adventure, Seq.Of(front, inset));

    private static CardDefinition Omen(SpellDef? spell = null, string cost = "{1}{G}") =>
        Card2(Creature(), Inset(CardSubtype.Omen, spell ?? Draw, cost));

    private static Card Give(TestGame game, Player player, CardDefinition definition, ZoneType zone = ZoneType.Hand) =>
        game.Place(player, (Card)DefinitionBuild.Build(definition, new CardBuildContext(player, null, game.Services)), zone);

    private static CastOption[] Options(TestGame game, Player player, Card card)
    {
        using var scope = game.Game.EnterScope();
        return CastOptions.Candidates(player, game.Context(player)).Where(o => o.Card == card).ToArray();
    }

    private static async Task CastInset(TestGame game, Player player, Card card, params object[] targets)
    {
        var option = Options(game, player, card).Single(o => o.Alternative is AdventureAlternativeCost);
        foreach (var target in targets) game.Script(player).QueueTargets([target]);
        (await game.ActAsync(player, new PriorityAction.CastSpell(card, [], AlternativeCost: option.Alternative)))
            .Should().BeTrue("the inset is cast");
    }

    private static Spell Top(TestGame game) => game.Services.Stack.Top.Should().BeOfType<Spell>().Subject;

    private static void InLibraryOnce(Player owner, Card card)
    {
        card.Zone.Should().Be(ZoneType.Library);
        owner.Zones.Library.GetCards().Count(c => c == card).Should().Be(1);
        owner.Zones.Graveyard.GetCards().Should().NotContain(card);
        owner.Zones.Exile.GetCards().Should().NotContain(card);
    }

    [Theory]
    [InlineData(CardSubtype.Omen, "omen")]
    [InlineData(CardSubtype.Adventure, "adventure")]
    public void BothCastsAreOffered_EachAtItsOwnCost(CardSubtype kind, string label)
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Card2(Creature(), Inset(kind, Draw)));

        var options = Options(game, game.Alice, card);

        options.Select(o => (o.Kind, o.ManaCost.ToBraceString(), o.Label)).Should().BeEquivalentTo(new[]
        {
            (CastOptions.NormalKind, "{4}{U}", "Cast Test Drake"),
            (CastOptions.AdventureKind, "{1}{G}", $"Cast Test Gust ({label})"),
        });
    }

    [Fact]
    public async Task OnTheStack_AnOmenHasOnlyItsOwnCharacteristics_AndTheFrontsAgainAfter()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Omen());
        game.AddMana(game.Alice, "1G");

        await CastInset(game, game.Alice, card);

        card.Name.Should().Be("Test Gust");
        card.ManaCost.Should().Be("{1}{G}");
        card.ManaCostValue.TotalValue.Should().Be(2);
        CardColors.GetColors(card).Should().Equal(ManaColor.Green);
        CurrentCharacteristics.Types(card).Should().Equal(CardType.Sorcery);
        CurrentCharacteristics.Subtypes(card).Should().Equal(CardSubtype.Omen);

        await game.ResolveAsync();

        card.Name.Should().Be("Test Drake");
        card.ManaCost.Should().Be("{4}{U}");
        CardColors.GetColors(card).Should().Equal(ManaColor.Blue);
        CurrentCharacteristics.Types(card).Should().Equal(CardType.Creature);
        CurrentCharacteristics.Subtypes(card).Should().Equal(CardSubtype.Dragon);
    }

    [Fact]
    public async Task AResolvedOmen_IsShuffledIntoItsOwnersLibrary_AndNothingIsCastFromExile()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Omen());
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.AddMana(game.Alice, "1G");

        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();

        InLibraryOnce(game.Alice, card);
        shuffles.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        card.RuntimeExileCastAllowedCaster.Should().BeNull();
        Options(game, game.Alice, card).Should().BeEmpty();
    }

    [Fact]
    public async Task AnOmenCastByAnotherPlayer_GoesToItsOwnersLibrary()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Omen(), ZoneType.Exile);
        var cast = game.Record<SpellCastEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();

        await CastInsetByAnEffect(game, game.Bob, card);

        cast.Should().ContainSingle(e => e.Spell.Controller == game.Bob);
        InLibraryOnce(game.Alice, card);
        shuffles.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        game.Bob.Zones.Library.GetCards().Should().NotContain(card);
    }

    [Fact]
    public async Task ACounteredOmen_GoesToTheGraveyard_WithNoShuffle()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Omen());
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.AddMana(game.Alice, "1G");
        game.AddMana(game.Bob, "UU");

        await CastInset(game, game.Alice, card);
        (await game.CastAsync(game.Bob, counter, Top(game))).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard);
        shuffles.Should().BeEmpty();
    }

    [Fact]
    public async Task AnOmenWhoseTargetsAreAllIllegal_GoesToTheGraveyard_WithNoShuffle()
    {
        using var game = NewGame();
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var card = Give(game, game.Alice, Omen(new SpellDef(Seq.Of(TargetSpec.CreaturePermanent),
            new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.Of(1)))));
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.AddMana(game.Alice, "1G");

        await CastInset(game, game.Alice, card, bears);
        game.Leave(bears, ZoneType.Graveyard);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard);
        shuffles.Should().BeEmpty();
    }

    [Fact]
    public async Task ACopyOfAnOmen_MovesNoCard_AndTheOriginalIsStillShuffledIn()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Omen());
        var shuffles = game.Record<LibraryShuffledEvent>();
        var zoneAfterEach = new List<ZoneType>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => zoneAfterEach.Add(card.Zone));
        var hand = game.Bob.Zones.Hand.Count;
        game.AddMana(game.Alice, "1G");

        await CastInset(game, game.Alice, card);
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, Top(game), game.Bob);
        await game.ResolveAsync();

        zoneAfterEach.Should().Equal([ZoneType.Stack, ZoneType.Library], "the copy resolves first (CR 707.10)");
        game.Bob.Zones.Hand.Count.Should().Be(hand + 1, "the copy drew for its controller");
        InLibraryOnce(game.Alice, card);
        shuffles.Should().ContainSingle();
    }

    // CR 702.138a, 716.3a, 721.3 — an escape an effect gave the card casts its Omen, for the Omen's cost.
    [Fact]
    public async Task AnOmenThatEscaped_IsShuffledIntoTheLibrary()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Omen(), ZoneType.Graveyard);
        card.GrantRuntimeEscape(exileCount: 1);
        var other = game.Place(game.Alice, "Plains", ZoneType.Graveyard);
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.AddMana(game.Alice, "1G");

        await CastInset(game, game.Alice, card);
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();

        other.Zone.Should().Be(ZoneType.Exile);
        InLibraryOnce(game.Alice, card);
        shuffles.Should().ContainSingle();
    }

    [Fact]
    public async Task AReplacementOfTheMoveToTheLibrary_SendsTheOmenElsewhereOnce()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Omen());
        var moves = game.Record<CardMovedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.Services.Replacements.Register(new ExileInsteadOfTheLibrary(card));
        game.AddMana(game.Alice, "1G");

        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
        moves.Count(m => m.Card == card && m.FromZone == ZoneType.Stack).Should().Be(1);
        shuffles.Should().ContainSingle("the library is shuffled even so (CR 701.24c)");
    }

    [Theory]
    [InlineData(true, ZoneType.Command)]
    [InlineData(false, ZoneType.Library)]
    public async Task ACommanderCastAsAnOmen_IsItsOwnersChoice(bool toCommandZone, ZoneType expected)
    {
        using var game = NewGame(format: GameFormat.Commander);
        var card = Give(game, game.Alice, Omen());
        game.Game.Commanders.Designate(card, game.Alice, EmbeddedCardRepository.Shared);
        CommanderReturnReplacement.Register(game.Game);
        game.Script(game.Alice).QueueYesNo(toCommandZone);
        game.AddMana(game.Alice, "1G");

        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();

        card.Zone.Should().Be(expected);
    }

    [Fact]
    public async Task WhenTheOwnerLeaves_AnOmenOnTheStackLeavesWithThem()
    {
        using var game = NewGame(threeSeats: true);
        var card = Give(game, game.Alice, Omen(), ZoneType.Exile);
        game.SetTurn(game.Bob);
        Task? left = null;
        // Alice concedes while Bob's cast of her Omen is on the stack.
        game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell.Controller == game.Bob && left is null) left = game.Game.ConcedeWhenNextChecked(game.Alice);
        });

        await CastInsetByAnEffect(game, game.Bob, card);
        await left!.WaitAsync(HangGuard.Bound);

        card.HasLeftTheGame.Should().BeTrue("CR 800.4a");
        game.Services.Stack.Count.Should().Be(0);
        var bears = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Bob, "1G");
        (await game.CastAsync(game.Bob, bears)).Should().BeTrue("play goes on");
    }

    [Fact]
    public async Task AForkWithAnOmenOnTheStack_ResolvesItAsTheLiveGameDoes()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Omen());
        game.AddMana(game.Alice, "1G");
        await CastInset(game, game.Alice, card);

        var orders = new List<Guid[]>();
        for (var i = 0; i < 2; i++)
        {
            var fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            fork.State.IsComplete.Should().BeTrue();
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
            var copy = (Card)fork.State.CardMap[card.InstanceId];
            InLibraryOnce(fork.State.PlayerFor(game.Alice), copy);
            copy.RuntimeExileCastAllowedCaster.Should().BeNull();
            orders.Add([.. fork.State.PlayerFor(game.Alice).Zones.Library.GetCards().Select(c => c.InstanceId)]);
        }

        orders[1].Should().Equal(orders[0]);
        card.Zone.Should().Be(ZoneType.Stack, "the live game did not move");
        await game.ResolveAsync();
        InLibraryOnce(game.Alice, card);
    }

    [Fact]
    public async Task ASavedGameWithAnOmenOnTheStack_ReplaysToTheSameLibrary()
    {
        var definition = Omen();
        var table = Position(definition);
        using var live = table.Facade;
        var card = Assert.IsType<Card>(table.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Test Drake"),
            exactMatch: false);
        GameSnapshot? onStack = null;
        await table.RunAsync(prompt =>
        {
            if (card.Zone == ZoneType.Stack) onStack ??= live.SaveSnapshot();
            return card.Zone == ZoneType.Hand
                && prompt.LegalActions?.CastOptions?.SingleOrDefault(o => o.CardInstanceId == card.InstanceId
                    && o.Kind == CastOptions.AdventureKind) is { } option
                ? new CastSpellCommand(card.InstanceId, [], null, null, option.Id)
                : null;
        });
        table.Problems.Should().BeEmpty();
        onStack.Should().NotBeNull();
        InLibraryOnce(table.Alice, card);
        var order = table.Alice.Zones.Library.GetCards().Select(c => c.Name).ToArray();

        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(onStack))!,
            () => Position(definition).Facade).WaitAsync(HangGuard.Bound);

        var spell = replay.LiveStack.Top.Should().BeOfType<Spell>().Subject;
        spell.Card.Name.Should().Be("Test Gust");

        using var finished = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!,
            () => Position(definition).Facade).WaitAsync(HangGuard.Bound);
        finished.Alice.Zones.Library.GetCards().Select(c => c.Name).Should().Equal(order);

        static LiveTable Position(CardDefinition definition)
        {
            var table = LiveTable.Create(
                new Seat(Library: ["Forest", "Island", "Mountain", "Swamp", "Plains", "Shock"],
                    Battlefield: ["Forest", "Forest"]),
                new Seat(Library: ["Forest", "Island"]));
            table.KeepOpeningHands = true;
            var card = (Card)DefinitionBuild.Build(definition,
                new CardBuildContext(table.Alice, null, table.Facade.Game.Services));
            table.Facade.Game.Place(table.Alice, card, ZoneType.Hand);
            return table;
        }
    }

    [Fact]
    public async Task TheInsetCastForFreeByAResolvingSpell_ResolvesAsAnOmen_WithXZero()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Omen(new SpellDef(default, new EffectDef.Draw(new QuantityDef.X())), "{X}{G}"));
        var conjure = Give(game, game.Alice, new CardDefinition("Test Conjure", Layout.Normal, Seq.Of(new FaceDef(
            new PrintedFace("Test Conjure", "{1}", Seq.Of(CardType.Sorcery), default, default), default,
            new SpellDef(default, new EffectDef.CastFromHandForFree(2))))));
        var cast = game.Record<SpellCastEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueFromHand(card);
        game.AddMana(game.Alice, "1");

        (await game.CastAsync(game.Alice, conjure)).Should().BeTrue();
        await game.ResolveAsync();

        var inset = cast.Select(e => (Spell)e.Spell).Single(s => s.Card == card);
        inset.WasFreeCast.Should().BeTrue();
        (inset.ChosenX ?? 0).Should().Be(0);
        InLibraryOnce(game.Alice, card);
        shuffles.Should().ContainSingle();
    }

    [Fact]
    public async Task ADrawnOmen_IsANewObject_AndIsCastAsItsCreature()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Omen());
        game.AddMana(game.Alice, "1G");
        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Hand, game.Alice);

        card.CastFace.Should().BeNull("CR 400.7");
        card.ShuffleIntoLibraryOnResolution.Should().BeFalse();
        game.AddMana(game.Alice, "4U");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        card.Name.Should().Be("Test Drake");
    }

    [Fact]
    public async Task AnAdventure_IsExiled_AndItsCasterCastsTheCreatureFromThere()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, Card2(Creature(cost: "{U}"), Inset(CardSubtype.Adventure, Draw)));
        game.AddMana(game.Alice, "1G");
        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);

        game.AddMana(game.Alice, "U");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: Options(game, game.Alice, card).Single().Alternative))).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AnAdventureOfASorceryFront_LetsItsCasterCastTheSorceryFromExile()
    {
        using var game = NewGame();
        var front = new FaceDef(new PrintedFace("Test Study", "{U}", Seq.Of(CardType.Sorcery), default, default),
            default, Draw);
        var card = Give(game, game.Alice, Card2(front, Inset(CardSubtype.Adventure, Draw)));
        game.AddMana(game.Alice, "1G");
        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);

        game.AddMana(game.Alice, "U");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: Options(game, game.Alice, card).Single().Alternative))).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task AnAdventureOfALandFront_LetsItsCasterPlayTheLandFromExile()
    {
        using var game = NewGame();
        var front = new FaceDef(new PrintedFace("Test Grove", "", Seq.Of(CardType.Land), default, default), default);
        var card = Give(game, game.Alice, Card2(front, Inset(CardSubtype.Adventure, Draw)));
        game.AddMana(game.Alice, "1G");
        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue("CR 716.3d");

        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task TheFacadeOffersALandFrontBothWays()
    {
        var front = new FaceDef(new PrintedFace("Test Grove", "", Seq.Of(CardType.Land), default, default), default);
        var table = LiveTable.Create(new Seat(Library: ["Forest", "Island"], Battlefield: ["Forest", "Forest"]),
            new Seat(Library: ["Forest", "Island"]));
        table.KeepOpeningHands = true;
        using var facade = table.Facade;
        var card = (Card)DefinitionBuild.Build(Card2(front, Inset(CardSubtype.Adventure, Draw)),
            new CardBuildContext(table.Alice, null, facade.Game.Services));
        facade.Game.Place(table.Alice, card, ZoneType.Hand);
        var offered = new HashSet<string>();
        var playable = false;

        await table.RunAsync(prompt =>
        {
            if (card.Zone != ZoneType.Hand || prompt.LegalActions is not { CastOptions: { } options } legal) return null;
            foreach (var option in options.Where(o => o.CardInstanceId == card.InstanceId)) offered.Add(option.Label);
            playable |= legal.PlayableLandIds.Contains(card.InstanceId);
            return null;
        });

        table.Problems.Should().BeEmpty();
        offered.Should().BeEquivalentTo(["Cast Test Gust (adventure)"]);
        playable.Should().BeTrue("the land is still played (CR 305.1)");
    }

    [Fact]
    public async Task ALandExiledByAnotherPlayersAdventure_IsPlayedByThatPlayerAlone_AsAnyLandPlay()
    {
        using var game = NewGame(threeSeats: true);
        var card = Give(game, game.Alice, LandWithAdventure(), ZoneType.Exile);
        game.SetTurn(game.Bob);
        await CastInsetByAnEffect(game, game.Bob, card);
        card.Zone.Should().Be(ZoneType.Exile);

        game.SetTurn(game.Alice, turn: 2);
        (await Play(game.Alice)).Should().BeFalse("only the Adventure's caster may play it (CR 716.3d)");
        (await Play(game.Bob)).Should().BeFalse("it is not Bob's turn (CR 305.3)");
        game.SetTurn(game.Bob, turn: 3);
        (await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new AdventureAlternativeCost(card.AdventureSpec!)))).Should().BeFalse("not as an Adventure again (CR 716.3d)");
        (await Play(game.Bob)).Should().BeTrue();

        card.Controller.Should().BeSameAs(game.Bob);
        card.Owner.Should().BeSameAs(game.Alice);
        (await game.ActAsync(game.Bob, new PriorityAction.PlayLand(game.Place(game.Bob, "Forest", ZoneType.Hand))))
            .Should().BeFalse("it used the turn's land play (CR 305.2)");

        Task<bool> Play(Player player) => game.ActAsync(player, new PriorityAction.PlayLand(card));
    }

    [Fact]
    public async Task ALandThatLeftExile_IsNotPlayedFromThereAgain()
    {
        using var game = NewGame();
        var card = Give(game, game.Alice, LandWithAdventure());
        game.AddMana(game.Alice, "1G");
        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Graveyard, game.Alice);
            game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile, game.Alice);
        }

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeFalse("CR 400.7");
    }

    /// <summary>With mana only in the pool nothing else keeps the window open, so auto-pass would skip a cast that is offered.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void AWindowWithOnlyAnInsetToCast_IsNotADeadWindow(bool landFront, bool instantOnAnotherTurn)
    {
        using var game = NewGame();
        var inset = Inset(CardSubtype.Adventure, Draw, type: instantOnAnotherTurn ? CardType.Instant : CardType.Sorcery);
        var card = Give(game, game.Alice, landFront ? LandWithAdventure(inset) : Card2(Creature(), inset));
        if (instantOnAnotherTurn) game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "1G");
        using var scope = game.Game.EnterScope();
        var context = game.Context(game.Alice);

        PriorityLegalActions.Build(context).CastOptions.Should().ContainSingle(o => o.CardInstanceId == card.InstanceId);
        PriorityKinds.Build(context).Should().Contain(typeof(CastSpellCommand));
    }

    [Fact]
    public void AWindowWithASorceryInsetOnAnotherTurn_IsADeadWindow()
    {
        using var game = NewGame();
        Give(game, game.Alice, LandWithAdventure());
        game.SetTurn(game.Bob);
        using var scope = game.Game.EnterScope();

        PriorityKinds.IsPassOnly(PriorityKinds.Build(game.Context(game.Alice))).Should().BeTrue();
    }

    [Fact]
    public async Task ThroughTheFacade_TheInsetIsCast_TheLandPlayedFromExile_AndTheGameReplays()
    {
        var table = Position();
        using var live = table.Facade;
        var card = (Card)table.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Test Grove");
        await table.RunAsync(prompt => prompt.LegalActions switch
        {
            { CastOptions: { } options } when card.Zone == ZoneType.Hand
                && options.SingleOrDefault(o => o.CardInstanceId == card.InstanceId) is { } option
                => new CastSpellCommand(card.InstanceId, [], null, null, option.Id),
            { } legal when card.Zone == ZoneType.Exile && legal.PlayableLandIds.Contains(card.InstanceId)
                => new PlayLandCommand(card.InstanceId),
            _ => null,
        });

        table.Problems.Should().BeEmpty();
        card.Zone.Should().Be(ZoneType.Battlefield);
        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!,
            () => Position().Facade).WaitAsync(HangGuard.Bound);
        replay.Alice.Zones.Battlefield.GetCards().Should().Contain(c => c.Name == "Test Grove");

        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Library: ["Forest", "Island", "Swamp"], Battlefield: ["Forest", "Forest"]),
                new Seat(Library: ["Forest", "Island"]));
            table.KeepOpeningHands = true;
            var land = (Card)DefinitionBuild.Build(LandWithAdventure(),
                new CardBuildContext(table.Alice, null, table.Facade.Game.Services));
            table.Facade.Game.Place(table.Alice, land, ZoneType.Hand);
            return table;
        }
    }

    private static CardDefinition LandWithAdventure(FaceDef? inset = null) => Card2(
        new FaceDef(new PrintedFace("Test Grove", "", Seq.Of(CardType.Land), default, default), default),
        inset ?? Inset(CardSubtype.Adventure, Draw));

    private sealed class ExileInsteadOfTheLibrary(ICard card) : IReplacementEffect<ZoneMoveIntent>
    {
        public bool OneShot => false;
        public object Tag => this;
        public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            ReferenceEquals(intent.Card, card) && intent.ToZone == ZoneType.Library;

        public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            intent with { ToZone = ZoneType.Exile };
    }
}
