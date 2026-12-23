using System.Text.Json;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(PaidGraveyardReturnTriggerFamily.FamilyName)]
public sealed class SpitFlameInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        // The family's one card: its return is written for the Dragon it names.
        Assert.Equal("Spit Flame", name);
        await new SpitFlameInAGameTests().ItDealsFourToItsTargetAndTheOwnersDragonCanReturnIt(false);
    });

    private const string Flame = "Spit Flame";
    private const string Dragon = "Shivan Dragon";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name == Flame;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItDealsFourToItsTargetAndTheOwnersDragonCanReturnIt(bool fourSeats)
    {
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        var owner = fourSeats ? game.Players.Last() : game.Alice;
        game.SetTurn(owner);
        var flame = game.Place(owner, Flame, ZoneType.Hand);
        var victim = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Wall of Stone"));
        var mountain = Assert.IsAssignableFrom<Permanent>(game.Place(owner, "Mountain"));
        game.AddMana(owner, "{2}{R}");

        game.Enter(owner, Dragon);
        await game.ResolveAsync();
        Assert.Empty(game.Script(owner).YesNoAsked);

        Assert.True(await game.CastAsync(owner, flame, victim));
        await game.ResolveAsync();
        Assert.Equal(4, victim.MarkedDamage);
        Assert.Equal(ZoneType.Graveyard, flame.Zone);

        game.Enter(game.Bob, Dragon);
        game.Enter(owner, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Empty(game.Script(owner).YesNoAsked);
        Assert.False(mountain.IsTapped);

        var payer = new PaymentAgent(game.Script(owner), true);
        game.SetAgent(owner, payer);
        game.Script(owner).QueueManaFrom(mountain);
        game.Enter(owner, Dragon);
        await game.ResolveAsync();

        Assert.Single(payer.Offers);
        Assert.Empty(game.Script(game.Bob).YesNoAsked);
        Assert.True(mountain.IsTapped);
        Assert.Contains(flame, owner.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("declined")]
    [InlineData("cancelled")]
    public async Task TheSourceStaysInTheGraveyardUnlessRedWasPaid(string outcome)
    {
        using var game = new TestGame(playersGame: true);
        var flame = game.Place(game.Alice, Flame, ZoneType.Graveyard);
        if (outcome != "cancelled") game.AddMana(game.Alice, outcome == "missing" ? "{G}" : "{R}");
        var payer = new PaymentAgent(game.Script(game.Alice), outcome == "cancelled");
        game.SetAgent(game.Alice, payer);
        var mountain = outcome == "cancelled" ? Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Mountain")) : null;
        if (outcome == "cancelled") game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);

        game.Enter(game.Alice, Dragon);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, flame.Zone);
        Assert.Equal(outcome == "missing" ? 0 : 1, payer.Offers.Count);
        if (mountain is not null) Assert.False(mountain.IsTapped);
        Assert.Equal(outcome == "cancelled" ? 0 : 1, game.Alice.ManaPool.Total);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingTheGraveyardDoesNotRemoveTheOfferButPreventsTheReturn(bool goesBack)
    {
        using var game = new TestGame(playersGame: true);
        var flame = game.Place(game.Alice, Flame, ZoneType.Graveyard);
        game.AddMana(game.Alice, "{R}");
        var payer = new PaymentAgent(game.Script(game.Alice), true);
        game.SetAgent(game.Alice, payer);
        game.Enter(game.Alice, Dragon);
        using (game.Game.EnterScope())
        {
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            Assert.Single(game.Services.Stack.GetAll());
            game.Services.Zones.MoveCard(flame, ZoneType.Graveyard, ZoneType.Exile, game.Alice);
            if (goesBack) game.Services.Zones.MoveCard(flame, ZoneType.Exile, ZoneType.Graveyard, game.Alice);
        }

        await game.ResolveAsync();

        Assert.Single(payer.Offers);
        Assert.Equal(0, game.Alice.ManaPool.Red);
        Assert.Equal(goesBack ? ZoneType.Graveyard : ZoneType.Exile, flame.Zone);
    }

    [Fact]
    public async Task TwoPhysicalCopiesAndTwoEntriesProduceIndependentFirings()
    {
        using var game = new TestGame(playersGame: true);
        var alice = game.Place(game.Alice, Flame, ZoneType.Graveyard);
        var bob = game.Place(game.Bob, Flame, ZoneType.Graveyard);
        game.AddMana(game.Alice, "{R}{R}");
        game.AddMana(game.Bob, "{R}");
        var alicePays = new PaymentAgent(game.Script(game.Alice), true, false);
        var bobPays = new PaymentAgent(game.Script(game.Bob), true);
        game.SetAgent(game.Alice, alicePays);
        game.SetAgent(game.Bob, bobPays);
        game.Enter(game.Alice, Dragon);
        game.Enter(game.Alice, Dragon);
        game.Enter(game.Bob, Dragon);
        Assert.Equal(3, game.Services.Triggers.PendingCount);

        await game.ResolveAsync();

        Assert.Equal(2, alicePays.Offers.Count);
        Assert.Single(bobPays.Offers);
        Assert.Contains(alice, game.Alice.Zones.Hand.GetCards());
        Assert.Contains(bob, game.Bob.Zones.Hand.GetCards());
        Assert.Equal(1, game.Alice.ManaPool.Red);
        Assert.Equal(0, game.Bob.ManaPool.Red);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingAndStackedFiringsCanReturnTheNestedForksOwnCard(bool onStack)
    {
        using var live = new TestGame(playersGame: true);
        var flame = live.Place(live.Alice, Flame, ZoneType.Graveyard);
        live.Place(live.Alice, "Mountain");
        live.Enter(live.Alice, new Creature("Dragon witness", "{0}", 1, 1, subtypes: [CardSubtype.Dragon]));
        Assert.Equal(1, live.Services.Triggers.PendingCount);
        if (onStack) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);

        var first = SandboxGame.From(live.Players, new GameRandom(317), Agent,
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(first.State.IsComplete, string.Join("; ", first.State.StackCopyIssues.Cast<object>().Concat(first.State.OccurrenceIssues.Cast<object>())));
        var nested = SandboxGame.From(first.Game.Players, new GameRandom(318), Agent,
            first.Game.Services.Stack, first.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(nested.State.IsComplete, string.Join("; ", nested.State.StackCopyIssues.Cast<object>().Concat(nested.State.OccurrenceIssues.Cast<object>())));
        var copy = nested.State.CardMap[flame.InstanceId];
        var nestedOwner = nested.Game.Players.First();
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();

        Assert.Contains(copy, nestedOwner.Zones.Hand.GetCards());
        Assert.Equal(ZoneType.Graveyard, first.State.CardMap[flame.InstanceId].Zone);
        Assert.Equal(ZoneType.Graveyard, flame.Zone);

        static PaymentAgent Agent(Player _) => new(new ScriptedAgent { PlainAnswers = true }, true);
    }

    [Fact]
    public async Task ASpellCopyDealsFourAndOnlyTheOriginalCardCanReturn()
    {
        using var game = new TestGame(playersGame: true);
        var original = game.Place(game.Alice, Flame, ZoneType.Hand);
        var victim = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Wall of Stone"));
        var damage = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "{2}{R}");
        Assert.True(await game.CastAsync(game.Alice, original, victim));
        var spell = Assert.IsAssignableFrom<Majik.Core.Spells.Spell>(Assert.Single(game.Services.Stack.GetAll()));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Bob);

        await game.ResolveAsync();

        Assert.Equal(2, damage.Count);
        Assert.All(damage, hit =>
        {
            Assert.Same(victim, hit.TargetCard);
            Assert.Equal(4, hit.Amount);
        });
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Same(original, Assert.Single(game.Alice.Zones.Graveyard.GetCards()));
        Assert.Same(victim, Assert.Single(game.Bob.Zones.Graveyard.GetCards()));
        game.Enter(game.Bob, Dragon);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        game.AddMana(game.Alice, "{R}");
        game.SetAgent(game.Alice, new PaymentAgent(game.Script(game.Alice), true));
        game.Enter(game.Alice, Dragon);
        await game.ResolveAsync();
        Assert.Contains(original, game.Alice.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task AnIllegalCreatureTargetPreventsDamage()
    {
        using var game = new TestGame(playersGame: true);
        var flame = game.Place(game.Alice, Flame, ZoneType.Hand);
        var creature = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Wall of Stone"));
        game.AddMana(game.Alice, "{2}{R}");
        Assert.True(await game.CastAsync(game.Alice, flame, creature));

        game.Leave(creature, ZoneType.Hand);
        game.Enter(game.Bob, creature);
        await game.ResolveAsync();

        Assert.Equal(0, creature.MarkedDamage);
        Assert.Equal(ZoneType.Graveyard, flame.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheRealPaymentReplaysInTheSameGraveyardIncarnation(bool pay)
    {
        var table = Position();
        using var facade = table.Facade;
        var flame = table.In(table.Alice, ZoneType.Graveyard, Flame);
        var dragon = table.In(table.Alice, ZoneType.Hand, "Dragon Whelp");
        var cast = false;
        GameSnapshot? resolved = null;
        var asked = false;
        table.YesNoAnswer = pay;
        table.Observe = prompt =>
        {
            if (prompt.YesNoView?.SourceCardName != Flame) return;
            Assert.Equal(table.Alice.Id, prompt.PlayerId);
            Assert.Equal(ZoneType.Graveyard, flame.Zone);
            asked = true;
        };

        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || !table.IsMain || prompt.LegalActions is null) return null;
            if (!cast)
            {
                cast = true;
                return new CastSpellCommand(dragon.InstanceId, [], null, null);
            }
            if (asked && facade.LiveStack.IsEmpty) resolved ??= facade.SaveSnapshot();
            return null;
        });

        Assert.Empty(table.Problems);
        Assert.True(asked);
        Assert.NotNull(resolved);
        var zone = pay ? ZoneType.Hand : ZoneType.Graveyard;
        Assert.Equal(zone, flame.Zone);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(resolved))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Single(replay.Alice.Zones.GetZone(zone).GetCards(), card => card.Name == Flame);
        Assert.Equal(pay ? 5 : 4, replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Count(card => card.Name == "Mountain" && card.IsTapped));

        static LiveTable Position()
        {
            var t = LiveTable.Create(new Seat(Hand: ["Dragon Whelp"], Graveyard: [Flame],
                Battlefield: Enumerable.Repeat("Mountain", 5).ToArray()), new Seat());
            t.KeepOpeningHands = true;
            t.Seed = 348782;
            return t;
        }
    }

    private sealed class PaymentAgent(ScriptedAgent script, params bool[] answers) : StubAgent, IPlayerAgent
    {
        private readonly Queue<bool> _answers = new(answers);
        public List<PaymentOffer> Offers { get; } = [];

        public Task<bool> ChooseToPayAsync(GameContext? context, PaymentOffer offer, CancellationToken ct)
        {
            Offers.Add(offer);
            return Task.FromResult(_answers.Dequeue());
        }

        public Task<PaymentAnswer> ChoosePaymentAsync(GameContext context, PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext context, CancellationToken ct) =>
            script.ChoosePriorityActionAsync(context, ct);

        public Task<IReadOnlyList<ITriggeredAbility>> OrderTriggersAsync(GameContext context,
            IReadOnlyList<ITriggeredAbility> triggers, CancellationToken ct) => script.OrderTriggersAsync(context, triggers, ct);
    }
}
