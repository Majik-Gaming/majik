using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What an "enter as a copy" card is when it copies each kind of object (CR 614.12, 707.2, 707.5, 707.9), at two
/// and four seats: the last seat holds what is copied.</summary>
[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("a copy of each kind of object, and a game copied or saved while the copy question is open")]
public sealed class EntersAsCopyRulingsInAGameTests
{
    // ── What is copied ────────────────────────────────────────────────────────────────

    /// <summary>CR 707.2, 708.2a: the copiable values of a face-down creature are a nameless 2/2, and the copy is face up.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAFaceDownCreatureIsANamelessFaceUpTwoTwo(int seats)
    {
        using var game = Table(seats);
        var hidden = Theirs(game, "Hill Giant");
        hidden.MarkFaceDown();

        var clone = await Copy(game, "Clone", "3U", hidden);

        var values = game.Services.Effects.Compute(clone);
        values.Name.Should().BeEmpty();
        clone.IsFaceDown.Should().BeFalse();
        clone.GetEffectiveManaValue().Should().Be(0);
        Size(clone).Should().Be((2, 2));
        values.Subtypes.Should().BeEmpty();
    }

    /// <summary>CR 707.2: animation is no copy effect. The copy of an animated land is a land without power and toughness,
    /// also with a size exception.</summary>
    [Theory]
    [InlineData("Clone", "3U", 2)]
    [InlineData("Clone", "3U", 4)]
    [InlineData("Quicksilver Gargantuan", "5UU", 2)]
    [InlineData("Phyrexian Metamorph", "3U", 2)]
    public async Task ACopyOfAnAnimatedLandIsOnlyTheLand(string card, string mana, int seats)
    {
        using var game = Table(seats);
        var land = Theirs(game, "Mutavault");
        var other = Last(game);
        game.AddMana(other, "1");
        var animate = land.Abilities.OfType<ActivatedAbility>().Single(a => a.Label?.Contains("becomes", StringComparison.Ordinal) == true);
        (await game.ActivateAsync(other, animate)).Should().BeTrue();
        await game.ResolveAsync();
        land.IsEffectivelyCreature().Should().BeTrue();

        var copy = await Copy(game, card, mana, land);

        copy.Zone.Should().Be(ZoneType.Battlefield);
        copy.IsEffectivelyCreature().Should().BeFalse();
        game.Services.Effects.Compute(copy).Name.Should().Be("Mutavault");
        game.Services.Effects.Compute(copy).Types.Should().BeEquivalentTo(
            card == "Phyrexian Metamorph" ? new[] { CardType.Land, CardType.Artifact } : [CardType.Land]);
        if (card == "Quicksilver Gargantuan") return;
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, copy.Abilities.OfType<ActivatedAbility>().Single(a => a.Label?.Contains("becomes", StringComparison.Ordinal) == true)))
            .Should().BeTrue("the copy has the land's own animation");
        await game.ResolveAsync();
        Size(copy).Should().Be((2, 2));
    }

    /// <summary>CR 111.3, 707.2: a token is copied by the values it was created with, and the copy is a card.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfATokenIsACardWithTheTokensValues(int seats)
    {
        using var game = Table(seats);
        var other = Last(game);
        game.SetTurn(other);
        await ScenarioKit.Cast(game, other, "Raise the Alarm", "1W");
        await game.ResolveAsync();
        var token = other.Zones.Battlefield.GetCards().OfType<Permanent>().First(p => p.IsToken);

        var clone = await Copy(game, "Clone", "3U", token);

        game.Services.Effects.Compute(clone).Name.Should().Be("Soldier Token", "CR 111.4");
        Size(clone).Should().Be((1, 1));
        clone.IsToken.Should().BeFalse();
        game.Leave(clone, ZoneType.Hand);
        clone.Zone.Should().Be(ZoneType.Hand);
        clone.Name.Should().Be("Clone");
        clone.GetEffectiveManaValue().Should().Be(4);
    }

    /// <summary>CR 712.6d: the face that is up is copied.</summary>
    [Fact]
    public async Task ACopyOfATransformedCreatureIsItsBackFace()
    {
        using var game = Table(2);
        var delver = Theirs(game, "Delver of Secrets // Insectile Aberration");
        delver.MdfcState!.Transform();

        var clone = await Copy(game, "Clone", "3U", delver);

        game.Services.Effects.Compute(clone).Name.Should().Be("Insectile Aberration");
        Size(clone).Should().Be((3, 2));
        clone.HasEffectiveKeyword("Flying").Should().BeTrue();
        clone.GetEffectiveManaValue().Should().Be(0, "CR 202.3b");
    }

    /// <summary>CR 107.3i, 202.3b, 707.2: X is 0 for a copy, and its mana value is that of the copied cost.</summary>
    [Theory]
    [InlineData("Hill Giant", 4)]
    [InlineData("Llanowar Elves", 1)]
    [InlineData("Grizzly Bears", 2)]
    public async Task TheCopyHasTheCopiedManaValue(string source, int manaValue) =>
        (await Copied("Clone", "3U", source)).GetEffectiveManaValue().Should().Be(manaValue);

    [Fact]
    public async Task ACopyOfACreatureWithXEntersWithXZero()
    {
        using var game = Table(2);
        var walker = Theirs(game, "Hangarback Walker");
        walker.Counters.Add(CounterType.PlusOnePlusOne, 3);

        var clone = await Copy(game, "Clone", "3U", walker);

        clone.Zone.Should().Be(ZoneType.Graveyard, "no counters: a 0/0");
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty("no counter, so no Thopter");
    }

    /// <summary>CR 707.9d: with a size exception the ability that defines the size is not copied.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task QuicksilverGargantuanIsSevenSevenWhateverDefinesTheCopiedSize(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var goyf = Theirs(game, "Tarmogoyf");

        var copy = await Copy(game, "Quicksilver Gargantuan", "5UU", goyf);
        Size(copy).Should().Be((7, 7));
        var again = await Copy(game, "Clone", "3U", copy);
        Size(again).Should().Be((7, 7), "the exception is copiable (CR 707.9b)");
        var plain = await Copy(game, "Clone", "3U", goyf);
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        Size(plain).Should().Be((2, 3), "a creature and a land card; read by the copy itself");
    }

    /// <summary>CR 704.5j: the copy of its controller's own legend and that legend: one stays.</summary>
    [Fact]
    public async Task ACopyOfYourOwnLegendIsUnderTheLegendRule()
    {
        using var game = Table(2);
        var thalia = (Permanent)game.Place(game.Alice, "Thalia, Guardian of Thraben");
        game.Script(game.Alice).QueueFromBattlefield(thalia);

        var clone = await Copy(game, "Clone", "3U1", thalia);

        clone.Zone.Should().Be(ZoneType.Graveyard);
        thalia.Zone.Should().Be(ZoneType.Battlefield);
    }

    // ── Other kinds of permanent ──────────────────────────────────────────────────────

    /// <summary>CR 306.5b, 707.2: the printed loyalty, not the counters; its abilities can be activated.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CleverImpersonatorOfAPlaneswalkerEntersWithThePrintedLoyalty(int seats)
    {
        using var game = Table(seats);
        var source = Theirs(game, "Chandra, Torch of Defiance");
        source.Counters.Add(CounterType.Loyalty, 3);

        var copy = await Copy(game, "Clever Impersonator", "2UU", source);

        copy.IsEffectivelyCreature().Should().BeFalse();
        copy.GetEffectiveLoyalty().Should().Be(4);
        var minus = copy.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == -3);
        var giant = Theirs(game, "Hill Giant");
        game.Script(game.Alice).QueueTargets([giant]);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(minus, []))).Should().BeTrue();
        await game.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Graveyard);
        copy.GetEffectiveLoyalty().Should().Be(1);
        copy.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>CR 301.5: the copy of an attached Equipment enters unattached and equips on its own.</summary>
    [Fact]
    public async Task MasterworkOfIngenuityEntersUnattachedAndEquips()
    {
        using var game = Table(2);
        var bearer = Theirs(game, "Hill Giant");
        var axe = Theirs(game, "Bonesplitter");
        axe.AttachTo(bearer);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");

        var copy = await Copy(game, "Masterwork of Ingenuity", "1", axe);
        copy.AttachedTo.Should().BeNull();
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, copy.Abilities.OfType<ActivatedAbility>().Single(), bears)).Should().BeTrue();
        await game.ResolveAsync();

        Size(bears).Should().Be((4, 2));
        Size(bearer).Should().Be((5, 3));
    }

    /// <summary>CR 301.7: a crewed Vehicle is copied as a Vehicle that is no creature.</summary>
    [Fact]
    public async Task SculptingSteelOfAVehicleIsACrewableVehicle()
    {
        using var game = Table(2);
        var copter = Theirs(game, "Smuggler's Copter");

        var copy = await Copy(game, "Sculpting Steel", "3", copter);
        copy.IsEffectivelyCreature().Should().BeFalse();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueFromBattlefield(bears);
        game.Script(game.Alice).QueueChoice(_ => [bears]);
        (await game.ActivateAsync(game.Alice, copy.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true))).Should().BeTrue();
        await game.ResolveAsync();

        copy.IsEffectivelyCreature().Should().BeTrue();
        Size(copy).Should().Be((3, 3));
    }

    /// <summary>CR 707.2, 717: a copy of a levelled Class is level 1; of an unlocked Room, a Room with no door open (CR 709.5).</summary>
    [Theory]
    [InlineData("Copy Enchantment", "2U")]
    [InlineData("Mirrormade", "1UU")]
    [InlineData("Clever Impersonator", "2UU")]
    public async Task ACopiedRoomEntersWithBothDoorsLocked(string card, string mana)
    {
        using var game = Table(2);
        var room = Theirs(game, "Bottomless Pool // Locker Room");

        var copy = await Copy(game, card, mana, room);

        copy.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Effects.Compute(copy).Subtypes.Should().Contain(CardSubtype.Room);
        CardNames.Of(copy).Should().BeEmpty("no door is unlocked");
    }

    /// <summary>CR 303.4f, 303.4g, 702.11: an Aura copied as a spell enters attached to what its controller chooses; it does
    /// not target, so hexproof is no bar. With nothing it can enchant it goes to the graveyard.</summary>
    [Theory]
    [InlineData("Mirrormade", "1UU", 2)]
    [InlineData("Copy Enchantment", "2U", 4)]
    [InlineData("Clever Impersonator", "2UU", 2)]
    public async Task ACopiedAuraEntersAttachedToTheChosenPermanent(string card, string mana, int seats)
    {
        using var game = Table(seats);
        var first = Theirs(game, "Hill Giant");
        var bogle = Theirs(game, "Slippery Bogle");
        var aura = Theirs(game, "Pacifism");
        aura.AttachTo(first);
        game.Script(game.Alice).QueueFromPile(_ => aura);
        game.Script(game.Alice).QueueFromPile(offered =>
        {
            offered.Should().BeEquivalentTo([first, bogle]);
            return bogle;
        });

        var copy = await CastAndResolve(game, card, mana);

        copy.AttachedTo.Should().BeSameAs(bogle);
        game.Services.Effects.Compute(copy).Name.Should().Be("Pacifism");
    }

    // ── Lands and how they enter ──────────────────────────────────────────────────────

    /// <summary>CR 614.12, 707.5: "enters tapped unless" of the copied land is judged for the copy.</summary>
    [Theory]
    [InlineData("Copy Land", false, true)]
    [InlineData("Copy Land", true, false)]
    [InlineData("Vesuva", true, true)]
    [InlineData("Vesuva", false, true)]
    [InlineData("Echoing Deeps", true, true)]
    public async Task ACopiedCheckLandIsJudgedForTheCopy(string card, bool island, bool tapped)
    {
        using var game = Table(4);
        if (island) game.Place(game.Alice, "Island");
        var falls = card == "Echoing Deeps"
            ? (Permanent)game.Place(Last(game), "Sulfur Falls", ZoneType.Graveyard) : Theirs(game, "Sulfur Falls");
        game.Script(game.Alice).QueueFromPile(_ => falls);

        var copy = card == "Copy Land" ? await CastAndResolve(game, card, "2U") : await PlayLand(game, card);

        var values = game.Services.Effects.Compute(copy);
        values.Name.Should().Be("Sulfur Falls");
        copy.IsTapped.Should().Be(tapped);
        values.Types.Contains(CardType.Enchantment).Should().Be(card == "Copy Land");
        values.Subtypes.Contains(CardSubtype.Cave).Should().Be(card == "Echoing Deeps");
        copy.Abilities.OfType<ManaAbility>().Count(a => a.ManaGenerated.Colorless > 0).Should().Be(0, "not its own mana ability");
    }

    /// <summary>CR 614.12a, 616.1: the copy of a land that asks for life asks its own controller.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopiedShockLandAsksTheCopysController(bool pays)
    {
        using var game = Table(2);
        var vents = Theirs(game, "Steam Vents");
        game.Script(game.Alice).QueueFromPile(_ => vents);
        game.Script(game.Alice).QueueYesNo(pays);

        var copy = await CastAndResolve(game, "Copy Land", "2U");

        copy.IsTapped.Should().Be(!pays);
        game.Alice.LifeTotal.Should().Be(pays ? 18 : 20);
    }

    // ── The moment of the choice ──────────────────────────────────────────────────────

    /// <summary>CR 707.5: chosen as it enters, so a permanent gone in response is not offered and a new one is.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureGoneInResponseIsNotOffered(int seats)
    {
        using var game = Table(seats);
        var gone = Theirs(game, "Hill Giant");
        var stays = Theirs(game, "Grizzly Bears");
        var clone = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Clone", "3U");
        var bolt = game.Place(Last(game), "Lightning Bolt", ZoneType.Hand);
        game.AddMana(Last(game), "R");
        (await game.CastAsync(Last(game), bolt, gone)).Should().BeTrue();
        game.Script(game.Alice).QueueFromPile(offered =>
        {
            offered.Should().Equal(stays);
            return stays;
        });

        await game.ResolveAsync();

        game.Services.Effects.Compute(clone).Name.Should().Be("Grizzly Bears");
    }

    /// <summary>CR 614.12a: a creature entering at the same time is not on the battlefield yet; a card leaving the same
    /// graveyard at the same time is still there.</summary>
    [Theory]
    [InlineData("Clone")]
    [InlineData("Body Double")]
    public async Task WhatEntersTogetherWithTheCopier(string copier)
    {
        using var game = Table(2);
        var onBoard = Theirs(game, "Hill Giant");
        var left = game.Place(game.Bob, "Llanowar Elves", ZoneType.Graveyard);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var card = (Permanent)game.Place(game.Alice, copier, ZoneType.Graveyard);
        IReadOnlyList<ICard> offered = [];
        game.Script(game.Alice).QueueFromPile(cards => { offered = cards; return cards.First(c => c == onBoard || c == left); });

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync(
                [new ZoneMove(bears, ZoneType.Battlefield, game.Alice), new ZoneMove(card, ZoneType.Battlefield, game.Alice)],
                ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), null));

        bears.Zone.Should().Be(ZoneType.Battlefield);
        offered.Should().BeEquivalentTo(copier == "Clone" ? new ICard[] { onBoard } : [left, bears, card]);
        game.Services.Effects.Compute(card).Name.Should().Be(copier == "Clone" ? "Hill Giant" : "Llanowar Elves");
    }

    /// <summary>CR 707.2, 613.2: a copy under another player's control stays what it copied, and the source leaving changes nothing.</summary>
    [Fact]
    public async Task TheCopyOutlivesItsSource()
    {
        using var game = Table(4);
        var source = Theirs(game, "Hill Giant");
        var clone = await Copy(game, "Clone", "3U", source);

        game.Leave(source, ZoneType.Exile);
        clone.ChangeController(game.Bob);
        game.CheckStateBasedActions();

        game.Services.Effects.Compute(clone).Name.Should().Be("Hill Giant");
        Size(clone).Should().Be((3, 3));
    }

    /// <summary>CR 611.2, 707.2: a copy made as the permanent enters has no duration.</summary>
    [Theory]
    [InlineData("Clone", "3U")]
    [InlineData("Quicksilver Gargantuan", "5UU")]
    public async Task TheCopyLastsPastTheTurn(string card, string mana)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]), new TestSeat(Deck: ["Island", "Island"]));
        var clone = await Copy(game, card, mana, Theirs(game, "Hill Giant"));

        await game.RunTurnAsync(game.Bob);
        await game.RunTurnAsync(game.Alice, turn: 3);

        game.Services.Effects.Compute(clone).Name.Should().Be("Hill Giant");
        clone.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>CR 715.3a: a copy of a land Saga enters with its lore counter.</summary>
    [Theory]
    [InlineData("Vesuva")]
    [InlineData("Copy Land")]
    public async Task ACopyOfALandSagaEntersWithALoreCounter(string card)
    {
        using var game = Table(2);
        var saga = Theirs(game, "Urza's Saga");
        saga.Counters.Add(CounterType.Lore, 1);
        game.Script(game.Alice).QueueFromPile(_ => saga);

        var copy = card == "Copy Land" ? await CastAndResolve(game, card, "2U") : await PlayLand(game, card);

        copy.Counters.Count(CounterType.Lore).Should().Be(1);
        game.Services.Effects.Compute(copy).Subtypes.Should().Contain(CardSubtype.Saga);
    }

    // ── A game copied, and a game saved, while the question is open ───────────────────

    /// <summary>A search copies the game while its seat is asked: the copy is made whole or says what it lacks, and the game
    /// goes on unchanged.</summary>
    [Theory]
    [InlineData("Clone", "3U")]
    [InlineData("Voq, Torchbearer", "3B")]
    public async Task AGameCopiedWhileTheQuestionIsOpenLeavesTheGameAlone(string card, string mana)
    {
        using var game = Table(4);
        var source = card == "Clone" ? Theirs(game, "Hill Giant") : (Permanent)game.Place(Last(game), "Hill Giant", ZoneType.Graveyard);
        SandboxGame? copied = null;
        game.Script(game.Alice).QueueFromPile(_ =>
        {
            copied = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                null, game.Game.Services.TurnState, EmbeddedCardRepository.Shared);
            var there = (Permanent)copied.State.CardMap[source.InstanceId];
            copied.Game.Services.Effects.Compute(there).Name.Should().Be("Hill Giant");
            return source;
        });

        var copy = await CastAndResolve(game, card, mana);

        copied.Should().NotBeNull();
        game.Services.Effects.Compute(copy).Name.Should().Be("Hill Giant");
        source.Zone.Should().Be(card == "Clone" ? ZoneType.Battlefield : ZoneType.Graveyard);
        copied!.Game.Players[0].Zones.Battlefield.GetCards().Should().BeEmpty("the entry was not made there");
    }

    /// <summary>A save is a command log: with the copy question open, the restored game asks the same question, and each
    /// answer, "nothing" included, gives what it gives in the game that was saved.</summary>
    [Theory]
    [InlineData("Clone", "Hill Giant")]
    [InlineData("Clone", null)]
    [InlineData("Voq, Torchbearer", "Llanowar Elves")]
    [InlineData("Voq, Torchbearer", null)]
    public async Task AGameSavedWithTheQuestionOpenAsksItAgain(string card, string? chosen)
    {
        var table = Position();
        using var facade = table.Facade;
        GameSnapshot? saved = null;
        PromptDto? asked = null;
        table.ChoiceAnswer = prompt =>
        {
            if (!Asks(prompt)) return null;
            asked = prompt;
            saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()));
            return Answer(prompt);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.Alice.Zones.Hand.GetCards().Single(c => c.Name == card))));
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        asked!.Label.Should().Be($"{card} — choose what to enter as a copy of");
        asked.ChoiceView!.Min.Should().Be(0, "it may be declined");

        var prompts = new List<PromptDto>();
        Permanent? held = null;
        using var replay = await GameFacade.FromSnapshot(saved!, () => Position().Facade, onFacadeCreated: restored =>
            {
                held = (Permanent)restored.Seats[0].Zones.Hand.GetCards().Single(c => c.Name == card);
                restored.SubscribePrompts(prompt => { lock (prompts) prompts.Add(prompt); });
            })
            .WaitAsync(HangGuard.Bound);
        PromptDto open;
        lock (prompts) open = prompts[^1];
        Asks(open).Should().BeTrue();
        Offered(open).Should().Equal(Offered(asked));
        await replay.SubmitAsync(Answer(open) with { PlayerId = open.PlayerId }).WaitAsync(HangGuard.Bound);

        held!.Zone.Should().Be(card == "Clone" && chosen is null ? ZoneType.Graveyard : ZoneType.Battlefield);
        replay.Game.Services.Effects.Compute(held).Name.Should().Be(chosen ?? card);

        LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(7059));
            var made = LiveTable.Create(
                new Seat(Hand: [card], Battlefield: ["Island", "Swamp", "Island", "Swamp"]),
                new Seat(Battlefield: ["Hill Giant", "Grizzly Bears"], Graveyard: ["Llanowar Elves", "Craw Wurm"]));
            made.KeepOpeningHands = true;
            return made;
        }

        ChoiceCommand Answer(PromptDto prompt) => new(prompt.ChoiceView!.Kind, chosen is null ? []
            : [prompt.ChoiceOptions?.Single(o => o.Label == chosen).Id ?? prompt.Candidates!.Single(c => c.Name == chosen).InstanceId]);
        static bool Asks(PromptDto prompt) => prompt.Label?.Contains("enter as a copy", StringComparison.Ordinal) == true;
        static IEnumerable<string> Offered(PromptDto prompt) =>
            prompt.ChoiceOptions?.Select(o => o.Label) ?? prompt.Candidates!.Select(c => c.Name);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────

    private static TestGame Table(int seats) => seats == 4 ? new TestGame(carol: new(), dave: new()) : new TestGame();

    private static Player Last(TestGame game) => game.Game.PlayersAsSetUp[^1];

    private static Permanent Theirs(TestGame game, string name) => (Permanent)game.Place(Last(game), name);

    private static (int?, int?) Size(Permanent permanent) => (permanent.GetEffectivePower(), permanent.GetEffectiveToughness());

    private static async Task<Permanent> Copied(string card, string mana, string source)
    {
        using var game = Table(2);
        return await Copy(game, card, mana, Theirs(game, source));
    }

    private static async Task<Permanent> Copy(TestGame game, string card, string mana, Permanent source)
    {
        game.Script(game.Alice).QueueFromPile(offered => offered.Single(c => ReferenceEquals(c, source)));
        return await CastAndResolve(game, card, mana);
    }

    private static async Task<Permanent> CastAndResolve(TestGame game, string name, string mana)
    {
        game.SetTurn(game.Alice);
        var card = (Permanent)await ScenarioKit.Cast(game, game.Alice, name, mana);
        await game.ResolveAsync();
        return card;
    }

    private static async Task<Permanent> PlayLand(TestGame game, string name)
    {
        game.SetTurn(game.Alice);
        var land = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand((Majik.Core.Cards.Land)land))).Should().BeTrue();
        return land;
    }
}
