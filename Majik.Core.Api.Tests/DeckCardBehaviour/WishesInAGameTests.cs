using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4372 — CR 400.11b, 701.20: the wishes (a card you own from outside the game) in a real game, deck-built:
/// the sideboard is the "outside the game" source, the eligible cards match the card's filter, and the pick
/// is the person's. Karn, the Great Creator's -2 also reaches face-up exile (EldraziTronKarnInAGameTests).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("what a wish may take from outside the game, in which format, and what a countered, "
    + "declined, saved or copied one does")]
public sealed class WishesInAGameTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    private static void Sideboard(LiveTable t, params string[] names) =>
        t.Facade.PopulateSideboard(t.Alice, names.Select(n => DeckCardShellBuilder.Build(Repo.GetByName(n)!)).ToList());

    [Fact]
    public async Task GlitteringWish_PutsAMulticoloredCardFromTheSideboardIntoTheHand_AndExilesItself()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Glittering Wish"], Battlefield: ["Forest", "Plains"]), new Seat());
        Sideboard(t, "Dismember", "Lightning Helix");
        var wish = t.In(t.Alice, ZoneType.Hand, "Glittering Wish");
        var helix = t.In(t.Alice, ZoneType.Sideboard, "Lightning Helix");
        var dismember = t.In(t.Alice, ZoneType.Sideboard, "Dismember");
        await t.RunAsync(t.InMain(() => LiveTable.Cast(wish)));
        t.Problems.Should().BeEmpty();
        helix.Zone.Should().Be(ZoneType.Hand, "a multicolored card you own from outside the game");
        dismember.Zone.Should().Be(ZoneType.Sideboard, "a mono-colored card is not eligible");
        wish.Zone.Should().Be(ZoneType.Exile, "\"Exile Glittering Wish\"");
    }

    // CR 903.11 — no card is brought into a Commander game from outside the game by an effect that doesn't
    // say it does so in Commander.
    [Theory]
    [InlineData("Burning Wish", "{R}{R}", "Pyroclasm")]
    [InlineData("Cunning Wish", "{U}{U}{U}", "Counterspell")]
    [InlineData("Death Wish", "{B}{B}{B}", "Counterspell")]
    [InlineData("Living Wish", "{G}{G}", "Forest")]
    public async Task InACommanderGame_AWishFindsNothingOutsideTheGame(string name, string mana, string outside)
    {
        using var game = new TestGame(
            alice: new TestSeat(Commanders: ["Isamaru, Hound of Konda"], Sideboard: [outside]),
            bob: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            format: GameFormat.Commander);
        var wish = game.Place(game.Alice, name, ZoneType.Hand);
        var card = game.Alice.Zones.Sideboard.GetCards().Single();
        var life = game.Alice.LifeTotal;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);

        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Sideboard);
        wish.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(name == "Death Wish" ? life - (life + 1) / 2 : life);
    }

    [Theory]
    [InlineData("Burning Wish", "{1}{R}", CardType.Sorcery, ManaColor.Red)]
    [InlineData("Cunning Wish", "{2}{U}", CardType.Instant, ManaColor.Blue)]
    [InlineData("Glittering Wish", "{G}{W}", CardType.Sorcery, ManaColor.Green)]
    [InlineData("Living Wish", "{1}{G}", CardType.Sorcery, ManaColor.Green)]
    [InlineData("Death Wish", "{1}{B}{B}", CardType.Sorcery, ManaColor.Black)]
    public void AWishIsThePrintedCard(string name, string cost, CardType type, ManaColor color)
    {
        using var game = new TestGame();
        var owner = game.Alice;

        var card = NamedCardFactory.Create(name, owner);

        card.Name.Should().Be(name);
        card.ManaCost.Should().Be(cost);
        CurrentCharacteristics.ManaValue(card).Should().Be(ManaCost.Parse(cost).TotalValue);
        card.HasType(type).Should().BeTrue();
        CardColors.GetColors(card).Should().Contain(color).And.BeEquivalentTo(CardColors.OfManaCost(cost));
        card.Owner.Should().BeSameAs(owner);
        card.Controller.Should().BeSameAs(owner);
    }

    [Theory]
    [InlineData("Burning Wish", "RR", "Pyroclasm", "Lightning Bolt")]
    [InlineData("Cunning Wish", "UUU", "Counterspell", "Grizzly Bears")]
    [InlineData("Glittering Wish", "GW", "Lightning Helix", "Lightning Bolt")]
    [InlineData("Living Wish", "GG", "Grizzly Bears", "Lightning Bolt")]
    [InlineData("Living Wish", "GG", "Forest", "Lightning Bolt")]
    public async Task AWishTakesOnlyItsKindOfCard_AndExilesItself(string name, string mana, string eligible, string other)
    {
        using var game = new TestGame(alice: new TestSeat(Sideboard: [other, eligible]));
        var wish = game.Place(game.Alice, name, ZoneType.Hand);
        var taken = game.Alice.Zones.Sideboard.GetCards().Single(c => c.Name == eligible);
        var left = game.Alice.Zones.Sideboard.GetCards().Single(c => c.Name == other);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);

        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        await game.ResolveAsync();

        taken.Zone.Should().Be(ZoneType.Hand);
        left.Zone.Should().Be(ZoneType.Sideboard);
        wish.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 119.3 — half of 21, rounded up, is 11; an empty sideboard does not stop the life loss.
    [Theory]
    [InlineData(21, true)]
    [InlineData(20, false)]
    public async Task DeathWish_CostsHalfTheirLifeRoundedUp_WithOrWithoutACardToTake(int life, bool hasCard)
    {
        using var game = new TestGame(alice: new TestSeat(Life: life, Sideboard: hasCard ? ["Lightning Bolt"] : []));
        var wish = game.Place(game.Alice, "Death Wish", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "BBB");

        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(10);
        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(hasCard ? ["Lightning Bolt"] : []);
        wish.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 608.2h, 119.8 — consult the current life total and prohibitions when the loss happens.
    [Theory]
    [InlineData(false, 6)]
    [InlineData(true, 13)]
    public async Task DeathWishChecksLifeAfterThePick(bool prohibitLoss, int expectedLife)
    {
        using var game = new TestGame(alice: new TestSeat(Sideboard: ["Lightning Bolt"]));
        var caster = game.Alice;
        var wish = game.Place(caster, "Death Wish", ZoneType.Hand);
        game.SetTurn(caster);
        game.AddMana(caster, "BBB");
        (await game.CastAsync(caster, wish)).Should().BeTrue();
        game.Script(caster).QueueFromPile(cards =>
        {
            Fx.LoseLife(caster, 7);
            if (prohibitLoss)
                game.Services.Replacements.Register<LifeLossIntent>(
                    new LambdaReplacement<LifeLossIntent>((_, _) => true, (_, _) => null, prohibition: true));
            return cards.Single();
        });

        await game.ResolveAsync();

        caster.LifeTotal.Should().Be(expectedLife);
        wish.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task GoldenWish_TakesAnArtifactOrEnchantment_AndExilesItself()
    {
        using var game = new TestGame(alice: new TestSeat(Sideboard: ["Grizzly Bears", "Pacifism"]));
        var wish = game.Place(game.Alice, "Golden Wish", ZoneType.Hand);
        var bears = game.Alice.Zones.Sideboard.GetCards().Single(c => c.Name == "Grizzly Bears");
        var pacifism = game.Alice.Zones.Sideboard.GetCards().Single(c => c.Name == "Pacifism");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "WWWWW");

        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        await game.ResolveAsync();

        pacifism.Zone.Should().Be(ZoneType.Hand);
        bears.Zone.Should().Be(ZoneType.Sideboard);
        wish.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 406.3 — Coax also chooses a face-up card in exile, and stays in no special zone itself.
    [Fact]
    public async Task CoaxFromTheBlindEternities_TakesAnEldraziFromExile_AndGoesToTheGraveyard()
    {
        using var game = new TestGame(alice: new TestSeat(Sideboard: ["Grizzly Bears"]));
        var coax = game.Place(game.Alice, "Coax from the Blind Eternities", ZoneType.Hand);
        var eldrazi = game.Place(game.Alice, "Thought-Knot Seer", ZoneType.Exile);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UUU");

        (await game.CastAsync(game.Alice, coax)).Should().BeTrue();
        await game.ResolveAsync();

        eldrazi.Zone.Should().Be(ZoneType.Hand);
        coax.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 107.4, 119.3 — half of 13, rounded up, is 7.
    [Theory]
    [InlineData("Cruel Bargain")]
    [InlineData("Infernal Contract")]
    public async Task DrawingFourForHalfTheirLife_RoundsUp(string name)
    {
        using var game = new TestGame(
            alice: new TestSeat(Life: 13, Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"]));
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "BBB");

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(6);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(4);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 701.6a, 608.2n — a countered wish does nothing: it is exiled only as it resolves.
    [Fact]
    public async Task ACounteredDeathWish_GoesToTheGraveyard_AndCostsNothing()
    {
        using var game = new TestGame(alice: new TestSeat(Sideboard: ["Lightning Bolt"]));
        var wish = game.Place(game.Alice, "Death Wish", ZoneType.Hand);
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "BBB");
        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!)).Should().BeTrue();

        await game.ResolveAsync();

        wish.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20);
        game.Alice.Zones.Sideboard.GetCards().Should().ContainSingle();
    }

    // CR 608.2d — "you may": taking nothing is an answer, and the rest of the spell still happens.
    [Fact]
    public async Task ADeclinedDeathWish_TakesNothing_AndStillCostsHalfTheirLife()
    {
        using var game = new TestGame(alice: new TestSeat(Sideboard: ["Lightning Bolt"]));
        var wish = game.Place(game.Alice, "Death Wish", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "BBB");
        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        game.Script(game.Alice).QueueFromPile(_ => null);

        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Alice.Zones.Sideboard.GetCards().Should().ContainSingle();
        game.Alice.LifeTotal.Should().Be(10);
        wish.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 609.3 — no eligible card: nobody is asked.
    [Fact]
    public async Task AWishWithNoEligibleCard_AsksNobody()
    {
        using var game = new TestGame(alice: new TestSeat(Sideboard: ["Grizzly Bears"]));
        var wish = game.Place(game.Alice, "Burning Wish", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "RR");
        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        var asked = false;
        game.Script(game.Alice).QueueFromPile(offered =>
        {
            asked = true;
            return null;
        });

        await game.ResolveAsync();

        asked.Should().BeFalse();
        wish.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 400.11b — a game saved while the wish asks replays to the same offers, and a copy of the game made then
    // holds the same cards outside it.
    [Fact]
    public async Task AGameSavedOrCopiedWhileDeathWishAsks_HasTheSameCardsToOffer()
    {
        const int seed = 4372;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Death Wish"], Battlefield: ["Swamp", "Swamp", "Swamp"], Sideboard: ["Lightning Bolt", "Grizzly Bears"]),
            new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var wish = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Death Wish");
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (!Offers(prompt).Contains("Lightning Bolt"))
            {
                GameCommand command = prompt.PlayerId == live.Alice.Id
                    && prompt.LegalActions?.CastableCardIds.Contains(wish.InstanceId) == true
                    ? new CastSpellCommand(wish.InstanceId, [], null, null)
                    : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                        ? new ChooseManaCommand([])
                        : SnapshotReplayTests.NextCommand(live, prompt);
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }
            Offers(prompt).Should().BeEquivalentTo("Lightning Bolt", "Grizzly Bears");

            var copy = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: live.LiveStack);
            copy.State.Players[0].Wishboard.GetCards().Select(c => c.Name).Should().BeEquivalentTo("Lightning Bolt", "Grizzly Bears");

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var again = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) again = later;

            Offers(again).Should().Equal(Offers(prompt));
        }
        finally
        {
            await stop.CancelAsync();
        }

        static IReadOnlyList<string> Offers(PromptDto p) => [.. (p.Candidates ?? []).Select(c => c.Name)];
        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    // CR 109.5, 707.10 — "you" on a copy is the copy's controller, for the pick and for the life.
    [Fact]
    public async Task ACopyOfDeathWish_TakesFromItsControllersSideboard_AndCostsThatPlayerHalfTheirLife()
    {
        using var game = new TestGame(
            alice: new TestSeat(Sideboard: ["Lightning Bolt"]), bob: new TestSeat(Sideboard: ["Counterspell"]));
        var wish = game.Place(game.Alice, "Death Wish", ZoneType.Hand);
        var reverberate = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        var alices = game.Alice.Zones.Sideboard.GetCards().Single();
        var bobs = game.Bob.Zones.Sideboard.GetCards().Single();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "BBB");
        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        game.AddMana(game.Bob, "RR");
        (await game.CastAsync(game.Bob, reverberate, game.Services.Stack.Top!)).Should().BeTrue();

        await game.ResolveAsync();

        bobs.Zone.Should().Be(ZoneType.Hand);
        alices.Zone.Should().Be(ZoneType.Hand);
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((10, 10));
        wish.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 707.10, 704.5e, 701.6a — only the spell that resolved exiles itself. The copy shares
    // the printed card, but cannot mark the original while it waits on the stack.
    [Fact]
    public async Task ResolvingACopyLeavesTheOriginalUnmarkedAndCounterable()
    {
        using var game = new TestGame(
            alice: new TestSeat(Sideboard: ["Lightning Bolt"]), bob: new TestSeat(Sideboard: ["Counterspell"]));
        var wish = game.Place(game.Alice, "Cunning Wish", ZoneType.Hand);
        var copy = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        var counter = game.Bob.Wishboard.GetCards().Single();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UUU");
        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        var original = game.Services.Stack.Top!;
        game.AddMana(game.Bob, "RR");
        (await game.CastAsync(game.Bob, copy, original)).Should().BeTrue();

        using (game.Game.EnterScope())
        {
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
        }

        game.Services.Stack.Top.Should().BeSameAs(original);
        game.Alice.Wishboard.GetCards().Should().ContainSingle();
        counter.Zone.Should().Be(ZoneType.Hand);
        wish.ExileOnResolution.Should().BeFalse();
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, counter, original)).Should().BeTrue();
        await game.ResolveAsync();

        wish.Zone.Should().Be(ZoneType.Graveyard);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(wish, ZoneType.Graveyard, ZoneType.Hand, game.Alice);
        game.AddMana(game.Alice, "UUU");
        (await game.CastAsync(game.Alice, wish)).Should().BeTrue();
        wish.ExileOnResolution.Should().BeFalse();
        await game.ResolveAsync();
        wish.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task ACandidateThatLeftExileAndReturnedCannotBeTaken()
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var coax = game.Place(caster, "Coax from the Blind Eternities", ZoneType.Hand);
        var offered = game.Place(caster, "Thought-Knot Seer", ZoneType.Exile);
        game.SetTurn(caster);
        game.AddMana(caster, "UUU");
        (await game.CastAsync(caster, coax)).Should().BeTrue();
        game.Script(caster).QueueFromPile(cards =>
        {
            cards.Should().ContainSingle().Which.Should().BeSameAs(offered);
            game.Services.Zones.MoveCard(offered, ZoneType.Exile, ZoneType.Graveyard, caster);
            game.Services.Zones.MoveCard(offered, ZoneType.Graveyard, ZoneType.Exile, caster);
            return offered;
        });

        await game.ResolveAsync();

        offered.Zone.Should().Be(ZoneType.Exile, "the returned card is a new object (CR 400.7)");
        coax.Zone.Should().Be(ZoneType.Graveyard);
    }
}
