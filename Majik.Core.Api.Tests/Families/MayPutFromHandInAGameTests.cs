using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The shared "you may put a card from your hand onto the battlefield" instruction, on a hand-built frame: a creature
/// entering beside the source triggers it. Broodcaller Scourge's own games are in
/// <see cref="GroupedDamageHandEntryInAGameTests"/>.</summary>
public sealed class MayPutFromHandInAGameTests
{
    private const string Mammoth = "Kazandu Mammoth // Kazandu Valley";

    private static readonly CostSpellFilter AnyPermanent = new CostSpellFilter.PermanentCard();

    // CR 202.3, 202.3e. A bound of 0 offers cards of mana value 0, lands and {X} cards included.
    [Fact]
    public async Task ABoundOfZeroOffersCardsOfManaValueZero()
    {
        using var game = Table.New(deck: ScenarioKit.Library);

        var offered = await Offered(game, new(AnyPermanent, QuantityDef.Of(0)),
            "Forest", "Ornithopter", "Stonecoil Serpent", "Llanowar Elves");

        offered.Should().BeEquivalentTo("Forest", "Ornithopter", "Stonecoil Serpent");
    }

    // CR 110.4a, 712.6a. A double-faced card in a hand is its front face.
    [Theory]
    [InlineData(null, new[] { "Kazandu Mammoth", "Forest", "Spined Wurm" })]
    [InlineData(0, new[] { "Forest" })]
    [InlineData(3, new[] { "Kazandu Mammoth", "Forest" })]
    public async Task APermanentCardIsNeverAnInstantOrASorcery(int? bound, string[] expected)
    {
        using var game = Table.New(deck: ScenarioKit.Library);

        var offered = await Offered(game, new(AnyPermanent, bound is { } most ? QuantityDef.Of(most) : null),
            "Lightning Bolt", "Divination", "Bala Ged Recovery // Bala Ged Sanctuary", Mammoth, "Forest", "Spined Wurm");

        offered.Should().BeEquivalentTo(expected);
    }

    // CR 702.73a. A changeling has the subtype; a card that only has the word in its name does not.
    [Fact]
    public async Task ASubtypeFilterReadsTheSubtypeAndNotTheName()
    {
        using var game = Table.New(deck: ScenarioKit.Library);

        var offered = await Offered(game, new(CostSpellFilter.CreatureOfSubtype(CardSubtype.Dragon)),
            "Universal Automaton", "Dragonspeaker Shaman", "Shivan Dragon", "Forest");

        offered.Should().BeEquivalentTo("Universal Automaton", "Shivan Dragon");
    }

    [Fact]
    public async Task WithNothingEligibleThereIsNoPrompt()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var log = new DecisionLog();
        log.Attach(game.Game);
        Source(game, game.Alice, new(AnyPermanent));
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.Enter(game.Alice, "Grizzly Bears");

        await game.ResolveAsync();

        log.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>().Should().BeEmpty();
    }

    // CR 303.4f, 303.4g. An Aura put onto the battlefield this way is not targeted; with nothing to enchant it stays.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAuraIsAttachedAsItEntersOrStaysInHand(bool legal)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var land = legal ? (Permanent)game.Place(game.Bob, "Lotus Field") : null;

        var aura = (Permanent)await Put(game, new(AnyPermanent), "Spreading Seas");

        aura.Zone.Should().Be(legal ? ZoneType.Battlefield : ZoneType.Hand);
        if (land is not null) aura.AttachedTo.Should().BeSameAs(land);
    }

    // CR 310.12a. A Siege put onto the battlefield gets an opponent as its protector.
    [Fact]
    public async Task ABattleGetsItsProtector()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);

        var siege = (Permanent)await Put(game, new(AnyPermanent), "Invasion of Gobakhan // Lightshield Array");

        siege.Zone.Should().Be(ZoneType.Battlefield);
        siege.BattleProtectorId.Should().NotBeNull().And.NotBe(game.Alice.Id);
    }

    // CR 614.6, 614.17. A prohibited entry leaves the card, and a redirected one moves it once to the other zone.
    [Theory]
    [InlineData(null)]
    [InlineData(ZoneType.Exile)]
    public async Task AReplacedEntryHappensAsReplaced(ZoneType? instead)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        Source(game, game.Alice, new(AnyPermanent));
        var card = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var before = card.Ref;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Battlefield,
            (move, _) => instead is { } zone ? move with { ToZone = zone } : null));
        game.Script(game.Alice).QueueFromHand(card);
        var moves = game.Record<CardMovedEvent>();
        game.Enter(game.Alice, "Grizzly Bears");

        await game.ResolveAsync();

        card.Zone.Should().Be(instead ?? ZoneType.Hand);
        if (instead is null) card.Ref.Should().Be(before);
        moves.Count(move => ReferenceEquals(move.Card, card)).Should().Be(instead is null ? 0 : 1);
    }

    // CR 800.4a. The chooser leaves the game while asked: nothing enters and the game goes on.
    [Fact]
    public async Task AChooserWhoConcedesAtThePromptPutsNothing()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Hill Giant"], Battlefield: [GroupedDamageHandEntryInAGameTests.Scourge]),
            new Seat(), new Seat());
        var card = table.In(table.Alice, ZoneType.Hand, "Hill Giant");
        var scourge = table.In(table.Alice, ZoneType.Battlefield, GroupedDamageHandEntryInAGameTests.Scourge);
        table.Attack.Add(scourge.InstanceId);
        var moves = new List<CardMovedEvent>();
        table.Facade.EventBus.Subscribe<CardMovedEvent>(moves.Add);
        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (concession is not null || prompt.ChoiceOptions?.Any(option => option.Id == card.InstanceId) != true) return false;
            concession = table.Facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(_ => null);

        concession.Should().NotBeNull("the Scourge's trigger asks for the hand card");
        await concession!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        table.Alice.HasLost.Should().BeTrue();
        table.Bob.HasLost.Should().BeFalse();
        moves.Should().NotContain(move => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Battlefield);
    }

    // CR 400.2, 608.2d. While the chooser is asked, after a decline, and with nothing eligible (no prompt), neither the
    // opponents nor a spectator learn a card of the hand from a board view or an event.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpponentsAndSpectatorsNeverLearnTheHand(bool eligible)
    {
        string[] hand = eligible ? ["Hill Giant", "Verdant Force", "Lightning Bolt"] : ["Verdant Force", "Lightning Bolt"];
        var table = LiveTable.Create(
            new Seat(Hand: hand, Battlefield: [GroupedDamageHandEntryInAGameTests.Scourge]), new Seat(), new Seat());
        var facade = table.Facade;
        var scourge = table.In(table.Alice, ZoneType.Battlefield, GroupedDamageHandEntryInAGameTests.Scourge);
        var secrets = hand.Concat(table.Alice.Zones.Hand.CardsView.Select(card => card.InstanceId.ToString())).ToArray();
        table.Attack.Add(scourge.InstanceId);
        Player[] outsiders = [table.Bob, table.Carol, facade.Game.Spectator!];
        var seen = new List<string>();
        void See(string text) { lock (seen) seen.Add(text); }
        using var events = facade.SubscribeEnvelopes(envelope =>
        {
            foreach (var viewer in outsiders)
            {
                var own = viewer == facade.Game.Spectator ? envelope.Spectator : envelope.PerPlayer?.GetValueOrDefault(viewer.Id);
                See(JsonSerializer.Serialize(own ?? envelope.Public));
            }
        });
        var asked = new List<Guid>();
        table.ChoiceAnswer = prompt =>
        {
            if (prompt.ChoiceOptions?.Any(option => option.Label == "Hill Giant") != true) return null;
            asked.Add(prompt.PlayerId);
            foreach (var viewer in outsiders)
                See(JsonSerializer.Serialize(StateSnapshotter.Snapshot(facade.GameId, 1, facade.CurrentPhase,
                    table.Alice, facade.Seats, facade.Services.Stack, viewer)));
            return new ChoiceCommand(prompt.ChoiceView!.Kind, []);
        };

        await table.RunAsync(_ => null);

        table.Problems.Should().BeEmpty();
        table.Bob.LifeTotal.Should().BeLessThan(20, "the Scourge hit, so its ability triggered");
        asked.Should().Equal(eligible ? [table.Alice.Id] : []);
        table.Alice.Zones.Hand.CardsView.Select(card => card.Name).Should().Contain(hand);
        seen.Should().NotBeEmpty();
        foreach (var secret in secrets)
            seen.Should().NotContain(text => text.Contains(secret, StringComparison.OrdinalIgnoreCase), secret);
    }

    // CR 400.7. The chosen card left the hand and came back during the wait: it is a new object, not the one chosen.
    [Fact]
    public async Task ACardThatLeftTheHandAndReturnedDuringTheChoiceDoesNotEnter()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        Source(game, game.Alice, new(AnyPermanent));
        var card = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var before = card.Ref;
        game.Script(game.Alice).QueueFromHand(_ =>
        {
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Graveyard, game.Alice);
            game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand, game.Alice);
            return card;
        });
        game.Enter(game.Alice, "Grizzly Bears");

        await game.ResolveAsync();

        card.Ref.Should().NotBe(before);
        card.Zone.Should().Be(ZoneType.Hand);
    }

    private static void Source(TestGame game, Player you, EffectDef.MayPutFromHand effect)
    {
        var frame = new TriggeredAbilityDef(
            new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), Another: true), effect);
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 6).WithAbility(frame).Build();
        game.Place(you, DefinitionBuild.Build(definition, you));
    }

    /// <summary>The names the instruction offers from this hand; it declines.</summary>
    private static async Task<IReadOnlyList<string>> Offered(TestGame game, EffectDef.MayPutFromHand effect, params string[] hand)
    {
        Source(game, game.Alice, effect);
        foreach (var name in hand) game.Place(game.Alice, name, ZoneType.Hand);
        IReadOnlyList<string>? offered = null;
        game.Script(game.Alice).QueueFromHand(options =>
        {
            offered = options.Select(card => card.Name).ToArray();
            return null;
        });
        game.Enter(game.Alice, "Grizzly Bears");

        await game.ResolveAsync();

        offered.Should().NotBeNull("the instruction asks when a card is eligible");
        game.Alice.Zones.Hand.CardsView.Should().HaveCount(hand.Length);
        return offered!;
    }

    private static async Task<Card> Put(TestGame game, EffectDef.MayPutFromHand effect, string name)
    {
        Source(game, game.Alice, effect);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(card);
        game.Enter(game.Alice, "Grizzly Bears");

        await game.ResolveAsync();

        return card;
    }
}
