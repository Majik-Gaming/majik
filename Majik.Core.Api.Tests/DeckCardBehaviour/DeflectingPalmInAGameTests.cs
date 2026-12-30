using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #3991 — Deflecting Palm's return damage is dealt by Deflecting Palm (CR
/// 609.7): "... Deflecting Palm deals that much damage to that source's
/// controller." In Bob's turn he casts Lightning Bolt at Alice; she answers
/// with Deflecting Palm. The Bolt's 3 damage to her is prevented, and Bob is
/// dealt 3 by the Palm: one damage event, whose source is the Palm card.
/// <para>#5873 — Deflecting Palm's rider deals damage, and that damage is a new event (CR 615.5, 614.5): the shield,
/// used up when it applied, does not see it. Before the fix, a Palm and then a damage source controlled by the Palm's
/// own controller (a Bolt at herself, the 1 damage of her Battlefield Forge) recursed until the process died of a
/// stack overflow: the likely crash of the AureliaAggro bot game, whose deck holds both cards.</para>
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class DeflectingPalmInAGameTests
{
    [Fact]
    public async Task ThePrevention_AndTheReturnDamage_FromThePalm()
    {
        var t = LiveTable.Create(
            new Seat(Hand: new[] { "Deflecting Palm" }, Battlefield: new[] { "Mountain", "Plains" }),
            new Seat(Hand: new[] { "Lightning Bolt" }, Battlefield: new[] { "Mountain" }));
        var palm = t.In(t.Alice, ZoneType.Hand, "Deflecting Palm");
        var bolt = t.In(t.Bob, ZoneType.Hand, "Lightning Bolt");
        t.PreferTargets.Add(t.Alice.Id);
        var events = new List<DamageDealtEvent>();
        t.Facade.EventBus.Subscribe<DamageDealtEvent>(e => { lock (events) events.Add(e); });

        GameCommand? Bob(PromptDto p) =>
            bolt.Zone == ZoneType.Hand && !t.AliceTurn && t.IsMain && t.StackCount == 0 ? LiveTable.Cast(bolt) : null;
        GameCommand? Alice(PromptDto p) =>
            palm.Zone == ZoneType.Hand && !t.AliceTurn && t.StackCount == 1 ? LiveTable.Cast(palm) : null;

        await t.RunAsync(Alice, Bob, maxTurns: 2);

        t.Problems.Should().BeEmpty();
        palm.Zone.Should().Be(ZoneType.Graveyard, "Alice cast Deflecting Palm in response");
        bolt.Zone.Should().Be(ZoneType.Graveyard);
        t.Alice.LifeTotal.Should().Be(20, "the Bolt's damage to Alice is prevented");
        t.Bob.LifeTotal.Should().Be(17, "Deflecting Palm deals that much damage to the Bolt's controller");
        List<DamageDealtEvent> seen;
        lock (events) seen = events.ToList();
        var toBob = seen.Where(e => ReferenceEquals(e.TargetPlayer, t.Bob)).Should().ContainSingle("one damage event for the Palm's damage").Subject;
        toBob.SourceCard.Should().BeSameAs(palm, "Deflecting Palm deals the damage, not its caster (CR 609.7)");
        toBob.Amount.Should().Be(3);
        seen.Where(e => ReferenceEquals(e.TargetPlayer, t.Alice)).Should().BeEmpty("the Bolt's damage was prevented");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlayerCanChooseEitherTheOriginalSpellOrItsCopy(bool chooseCopy)
    {
        using var game = new TestGame(carol: new TestSeat(), dave: new TestSeat());
        var you = game.Alice;
        var originalController = game.Bob;
        var copyController = game.Carol;
        var bolt = game.Place(originalController, "Lightning Bolt", ZoneType.Hand);
        var twincast = game.Place(copyController, "Twincast", ZoneType.Hand);
        var palm = game.Place(you, "Deflecting Palm", ZoneType.Hand);
        game.AddMana(originalController, "R");
        game.AddMana(copyController, "UU");
        game.AddMana(you, "RW");
        Assert.True(await game.CastAsync(originalController, bolt, you));
        var stack = game.Services.Stack;
        var original = Assert.IsType<Majik.Core.Spells.Spell>(Assert.Single(stack.GetAll()));
        Assert.True(await game.CastAsync(copyController, twincast, original));
        game.Script(copyController).QueueTargets([you]);
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context());
        Assert.Equal(2, stack.Count);

        game.Script(you).QueueFromPile(options =>
        {
            Assert.Contains(palm, options); // The resolving spell is still on the stack (CR 609.7a).
            return bolt;
        });
        game.Script(you).QueueMode(chooseCopy ? 1 : 0);
        Assert.True(await game.CastAsync(you, palm));
        await game.ResolveAsync();

        Assert.Equal(17, you.LifeTotal);
        Assert.Equal(chooseCopy ? 20 : 17, originalController.LifeTotal);
        Assert.Equal(chooseCopy ? 17 : 20, copyController.LifeTotal);
    }

    private sealed class Steps
    {
        private readonly List<(Func<PromptDto, bool> When, Func<PromptDto, GameCommand?> Do)> _steps = [];
        private int _next;
        public int Done => _next;
        public Steps Then(Func<PromptDto, bool> when, Func<PromptDto, GameCommand?> act) { _steps.Add((when, act)); return this; }

        public GameCommand? Run(PromptDto p)
        {
            if (_next >= _steps.Count || !_steps[_next].When(p)) return null;
            var command = _steps[_next].Do(p);
            if (command is not null) _next++;
            return command;
        }
    }

    private static bool AliceMain(LiveTable t) => t.AliceTurn && t.IsMain && t.StackCount == 0;

    // CR 605.3, 120.3, 615.5. The Forge's 1 damage to its controller is prevented, and the Palm deals that 1 back to her.
    [Fact]
    public async Task PalmThenBattlefieldForge_PreventsTheForgesDamageOnce_AndDealsItBackAsANewEvent()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Deflecting Palm", "Lightning Bolt"], Battlefield: ["Battlefield Forge", "Mountain", "Plains"],
                Library: ["Memnite", "Memnite"]),
            new Seat());
        t.Alice.AutoPayKeepsLastLife = false;
        t.Facade.Game.Services.Replacements.RegisterSuppressor(new DamageRecursionGuard());
        var forge = t.In(t.Alice, ZoneType.Battlefield, "Battlefield Forge");
        var mountain = t.In(t.Alice, ZoneType.Battlefield, "Mountain");
        var plains = t.In(t.Alice, ZoneType.Battlefield, "Plains");
        var palm = t.In(t.Alice, ZoneType.Hand, "Deflecting Palm");
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        t.PreferTargets.Add(t.Bob.Id);
        // The Palm is paid with the Mountain and the Plains; the Bolt's {R} comes from the Forge, the only source left.
        t.ManaAnswer = _ => new ChooseManaCommand(palm.Zone == ZoneType.Graveyard
            ? [forge.InstanceId] : [mountain.InstanceId, plains.InstanceId]);
        var steps = new Steps()
            .Then(_ => AliceMain(t), _ => LiveTable.Cast(palm))
            .Then(_ => AliceMain(t) && palm.Zone == ZoneType.Graveyard, _ => LiveTable.Cast(bolt));

        await t.RunAsync(steps.Run);

        t.Problems.Should().BeEmpty();
        steps.Done.Should().Be(2, "the Palm was cast and resolved, then the Bolt was cast with the Forge");
        t.Bob.LifeTotal.Should().Be(17, "the Bolt resolved");
        t.Alice.LifeTotal.Should().Be(19, "the Forge's 1 was prevented; the Palm dealt that 1 to Alice, its controller");
    }

    // CR 614.5, 615.5. Palm against Palm in a real game: each rider meets the other player's shield, and it ends.
    [Fact]
    public async Task PalmAgainstPalm_BothShieldsAreUsed_AndTheGameGoesOnToTheNextTurn()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Deflecting Palm", "Lightning Bolt"], Battlefield: ["Mountain", "Plains", "Mountain"],
                Library: ["Memnite", "Memnite", "Memnite"]),
            new Seat(Hand: ["Deflecting Palm"], Battlefield: ["Mountain", "Plains"], Library: ["Memnite", "Memnite", "Memnite"]));
        var alicePalm = t.In(t.Alice, ZoneType.Hand, "Deflecting Palm");
        t.Facade.Game.Services.Replacements.RegisterSuppressor(new DamageRecursionGuard());
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        var bobPalm = t.In(t.Bob, ZoneType.Hand, "Deflecting Palm");
        var alice = new Steps()
            .Then(_ => AliceMain(t), _ => LiveTable.Cast(bolt))
            .Then(_ => t.AliceTurn && bobPalm.Zone == ZoneType.Stack, _ => LiveTable.Cast(alicePalm));
        var bob = new Steps().Then(_ => t.AliceTurn && bolt.Zone == ZoneType.Stack, _ => LiveTable.Cast(bobPalm));
        t.PreferTargets.Add(t.Bob.Id);
        t.PreferTargets.Add(bobPalm.InstanceId);
        t.PreferTargets.Add(bolt.InstanceId);

        await t.RunAsync(alice.Run, bob.Run, maxTurns: 2);

        t.Problems.Should().BeEmpty();
        alice.Done.Should().Be(2);
        bob.Done.Should().Be(1);
        t.BobHadATurn.Should().BeTrue("the game went on past the turn");
        // Bolt to Bob: Bob's Palm prevents it and deals 3 to Alice; Alice's Palm prevents that and deals 3 to Bob.
        t.Alice.LifeTotal.Should().Be(20);
        t.Bob.LifeTotal.Should().Be(17);
        t.Facade.Game.Services.Replacements.Count.Should().Be(0, "both shields are used up");
    }

    // A saved game restored at the point of prevention (the Bolt on the stack, the shield live) resolves the same way.
    // The restored game replays the first game's commands and so builds the same shield on its own bus.
    [Fact]
    public async Task ASavedGame_RestoredWithTheShieldLiveAndTheBoltOnTheStack_PreventsOnceAndDealsTheRider()
    {
        using var original = Table();
        using var play = new Play(original);
        await play.Start();
        var main = await play.Until(p => AtMain(original, p));
        await play.Answer(main, LiveTable.Cast(Card(original, "Lightning Bolt")));
        var boltOnStack = await play.Until(p => original.LiveStack.Count == 1 && p.PlayerId == original.Alice.Id
            && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
        // Palm in response, choosing the Bolt: the source exists as Palm resolves (CR 609.7).
        await play.Answer(boltOnStack, LiveTable.Cast(Card(original, "Deflecting Palm")));
        var shielded = await play.Until(p => Card(original, "Deflecting Palm").Zone == ZoneType.Graveyard
            && original.LiveStack.Count == 1 && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
        original.Game.Services.Replacements.Count.Should().Be(1, "the shield is live");

        using var atPrevention = await GameFacade.FromSnapshot(Save(original), Table).WaitAsync(HangGuard.Bound);
        atPrevention.Game.Services.Replacements.Count.Should().Be(1, "restored with the shield live");
        atPrevention.LiveStack.Count.Should().Be(1, "restored with the Bolt on the stack");
        using var preventionPlay = new Play(atPrevention);

        // A save requested inside the rider records the last stable prompt. Replaying from that
        // prompt must consume the shield exactly once, even though it has already gone in memory.
        GameSnapshot? duringRider = null;
        original.EventBus.Subscribe<DamageDealtEvent>(_ => duringRider = Save(original));
        await play.Answer(shielded, new PassPriorityCommand());
        await play.Until(p => AtMain(original, p) && Card(original, "Lightning Bolt").Zone == ZoneType.Graveyard);
        duringRider.Should().NotBeNull();
        using var replay = await GameFacade.FromSnapshot(duringRider!, Table).WaitAsync(HangGuard.Bound);
        using var replayPlay = new Play(replay);
        var priority = replay.GetState().PriorityPlayerId;
        priority.Should().NotBeNull();
        await replayPlay.Answer(priority!.Value, new PassPriorityCommand());
        await replayPlay.Until(p => AtMain(replay, p) && Card(replay, "Lightning Bolt").Zone == ZoneType.Graveyard);
        Position(replay).Should().Be(Position(original));
        await preventionPlay.Answer(atPrevention.Alice.Id, new PassPriorityCommand());
        await preventionPlay.Until(p => AtMain(atPrevention, p) && Card(atPrevention, "Lightning Bolt").Zone == ZoneType.Graveyard);

        foreach (var game in new[] { original, atPrevention, replay })
        {
            game.Alice.LifeTotal.Should().Be(17, "prevented once, and the rider's 3 is a new event");
            game.Game.Services.Replacements.Count.Should().Be(0);
        }
        Position(atPrevention).Should().Be(Position(original));
        using var spent = await GameFacade.FromSnapshot(Save(original), Table).WaitAsync(HangGuard.Bound);
        spent.Game.Services.Replacements.Count.Should().Be(0);
        Position(spent).Should().Be(Position(original));
    }

    private const int Seed = 5873;

    private static GameFacade Table()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Deflecting Palm", "Lightning Bolt"], Battlefield: ["Mountain", "Plains", "Mountain"],
                Library: ["Memnite", "Memnite", "Memnite"]),
            new Seat(), new Seat()).Facade;
        table.Game.Services.Replacements.RegisterSuppressor(new DamageRecursionGuard());
        return table;
    }

    private static Card Card(GameFacade game, string name) =>
        (Card)new[] { ZoneType.Hand, ZoneType.Stack, ZoneType.Graveyard, ZoneType.Battlefield, ZoneType.Library }
            .SelectMany(zone => game.Alice.Zones.GetZone(zone)!.CardsView).Single(c => c.Name == name);

    private static bool AtMain(GameFacade game, PromptDto p) =>
        p.PlayerId == game.Alice.Id && game.ActivePlayerId == game.Alice.Id
        && game.CurrentPhase == StepStateType.PreCombatMain && game.LiveStack.Count == 0
        && p.ExpectedKinds.Contains(nameof(PassPriorityCommand));

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static string Position(GameFacade game) =>
        System.Text.RegularExpressions.Regex.Replace(
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount), "#[a-f0-9]{6}", "");

    private sealed class Play : IDisposable
    {
        private readonly GameFacade _game;
        private readonly Channel<PromptDto> _prompts = Channel.CreateUnbounded<PromptDto>();
        private readonly IDisposable _subscription;

        internal Play(GameFacade game)
        {
            _game = game;
            _subscription = game.SubscribePrompts(p => _prompts.Writer.TryWrite(p));
        }

        internal Task Start() => _game.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);

        internal Task Answer(PromptDto prompt, GameCommand command) => Answer(prompt.PlayerId, command);

        internal Task Answer(Guid playerId, GameCommand command) =>
            _game.SubmitAsync(command with { PlayerId = playerId }).WaitAsync(HangGuard.Bound);

        internal async Task<PromptDto> Until(Func<PromptDto, bool> stop)
        {
            while (true)
            {
                var prompt = await _prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (stop(prompt)) return prompt;
                GameCommand command = prompt.ExpectedKinds[0] switch
                {
                    nameof(MulliganCommand) => new MulliganCommand(true),
                    nameof(DeclareAttackersCommand) => new DeclareAttackersCommand([]),
                    nameof(DeclareBlockersCommand) => new DeclareBlockersCommand([]),
                    nameof(ChooseTargetsCommand) => new ChooseTargetsCommand([_game.Alice.Id]),
                    nameof(ChooseManaCommand) => new ChooseManaCommand([]),
                    nameof(ChoiceCommand) => new ChoiceCommand(prompt.ChoiceView!.Kind, [Card(_game, "Lightning Bolt").InstanceId]),
                    _ when prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) => new PassPriorityCommand(),
                    _ => throw new InvalidOperationException(string.Join(", ", prompt.ExpectedKinds)),
                };
                await Answer(prompt, command);
            }
        }

        public void Dispose() => _subscription.Dispose();
    }
}
