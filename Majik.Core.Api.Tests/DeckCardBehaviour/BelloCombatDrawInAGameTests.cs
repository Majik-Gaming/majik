using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardData.Defined.Generated;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(StaticCombatDrawAnimationFamily.FamilyName)]
public sealed class BelloCombatDrawInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private const string Bello = BelloBardOfTheBrambles.CardName;
    private const string Archive = "Hedron Archive";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachQualifyingAttackerDrawsOnlyWhenItHitsAPlayer(int seats)
    {
        var alice = new Seat(Battlefield: [Bello, Archive, "Leyline of the Void", "Juggernaut", "Sol Ring", "Grafted Exoskeleton",
            "Market Festival", "Forest"]);
        var bob = new Seat(Battlefield: [Archive, "Colossal Dreadmaw"]);
        var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
        using var game = table.Facade;
        var bello = Of(table.Alice, Bello);
        var artifact = Of(table.Alice, Archive);
        var enchantment = Of(table.Alice, "Leyline of the Void");
        var artifactCreature = Of(table.Alice, "Juggernaut");
        var aura = Of(table.Alice, "Market Festival");
        aura.AttachTo(Of(table.Alice, "Forest"));
        var excluded = new[] { Of(table.Alice, "Sol Ring"), Of(table.Alice, "Grafted Exoskeleton"), aura, Of(table.Bob, Archive) };
        var animated = new[] { artifact, enchantment, artifactCreature };
        var draws = new List<Player>();
        game.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (game.CurrentPhase == StepStateType.CombatDamage) draws.Add(e.Player);
        });
        var declared = false;
        var opposingTurn = false;
        table.AttackAnswer = prompt =>
        {
            if (prompt.PlayerId != table.Alice.Id) return null;
            declared = true;
            foreach (var card in animated)
            {
                card.GetEffectiveSubtypes().Should().Contain(CardSubtype.Elemental);
                (card.GetEffectivePower(), card.GetEffectiveToughness()).Should().Be((4, 4));
                card.HasEffectiveKeyword("Haste").Should().BeTrue();
                card.HasEffectiveKeyword("Indestructible").Should().BeTrue();
                prompt.AttackOptions.Should().Contain(option => option.AttackerId == card.InstanceId);
            }
            game.Game.Services.Effects.EffectiveTypes(artifact).Should().Contain(CardType.Artifact);
            game.Game.Services.Effects.EffectiveTypes(enchantment).Should().Contain(CardType.Enchantment);
            foreach (var card in excluded) card.IsEffectivelyCreature().Should().BeFalse();
            return new DeclareAttackersCommand(animated.Append(bello).Select(card => new AttackerDeclarationDto(card.InstanceId,
                seats == 4 && ReferenceEquals(card, enchantment) ? table.Carol.Id : table.Bob.Id)).ToArray());
        };
        table.Blocks.Add((Of(table.Bob, "Colossal Dreadmaw").InstanceId, artifactCreature.InstanceId));

        await table.RunAsync(_ => null, _ =>
        {
            if (game.ActivePlayerId != table.Bob.Id) return null;
            opposingTurn = true;
            artifact.IsEffectivelyCreature().Should().BeFalse();
            enchantment.IsEffectivelyCreature().Should().BeFalse();
            artifactCreature.HasEffectiveKeyword("Indestructible").Should().BeFalse();
            return null;
        }, maxTurns: 2);

        table.Problems.Should().BeEmpty();
        declared.Should().BeTrue();
        opposingTurn.Should().BeTrue();
        table.Bob.LifeTotal.Should().Be(seats == 2 ? 9 : 13, "Bello and the unblocked attackers deal damage to their respective defenders");
        if (seats == 4) table.Carol.LifeTotal.Should().Be(16, "the enchantment attacked the third seat");
        draws.Should().Equal([table.Alice, table.Alice], "only the two animated permanents hit a player");
        artifactCreature.Zone.Should().Be(ZoneType.Battlefield, "indestructible saves the blocked artifact creature from lethal damage");
    }

    [Fact]
    public async Task AStartedGrantSurvivesSourceLossAndCanBeForkedAfterItTriggers()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Mountain"]));
        using var scope = game.Game.EnterScope();
        var bello = (Permanent)game.Place(game.Alice, Bello);
        var artifact = (Permanent)game.Place(game.Alice, Archive);
        game.SetTurn(game.Alice);
        var silence = AbilityEffects.PermanentsLoseAll(artifact, Majik.Core.Targeting.ObjectFilter.Named(Bello));
        game.Services.Effects.Register(silence);
        bello.Abilities.Should().BeEmpty();
        artifact.IsEffectivelyCreature().Should().BeTrue();

        var cardCount = game.Alice.Zones.Hand.Count;
        DamageFunnel.Deal(game.Bob, 1, artifact, events: game.Services.EventBus);
        game.Services.Triggers.PendingCount.Should().Be(0, "noncombat damage does not fire the granted frame");
        DamageFunnel.Deal(game.Bob, 4, artifact, combat: true, events: game.Services.EventBus);
        game.Services.Triggers.PendingCount.Should().Be(1);
        var fork = GameStateCloner.Clone(game.Players);
        fork.IsComplete.Should().BeTrue("the pending trigger carries a typed rebind program");
        fork.Players[0].Game!.Services.Triggers.PendingCount.Should().Be(1);
        ((Permanent)fork.CardMap[artifact.InstanceId]).HasEffectiveKeyword("Haste").Should().BeTrue();

        game.Leave(bello, ZoneType.Graveyard);
        artifact.IsEffectivelyCreature().Should().BeFalse();
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(cardCount + 1, "the trigger already on its own persists (CR 113.7a)");
        fork.Players[0].Zones.Hand.Count.Should().Be(cardCount, "the fork has its own state");
    }

    [Fact]
    public async Task ACopyOfBelloGrantsItsOwnRecipientsExactlyOneTrigger()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Mountain"]));
        using var scope = game.Game.EnterScope();
        var original = (Permanent)game.Place(game.Bob, Bello);
        var copy = game.Place(game.Alice, new Creature("Fixture Copier", "{3}", 2, 2));
        var artifact = (Permanent)game.Place(game.Alice, Archive);
        game.SetTurn(game.Alice);
        artifact.IsEffectivelyCreature().Should().BeFalse();

        CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        game.Services.Effects.Register(TypeEffects.AddType(artifact, CardType.Enchantment));
        artifact.IsEffectivelyCreature().Should().BeTrue();
        DamageFunnel.Deal(game.Bob, 4, artifact, combat: true, events: game.Services.EventBus);
        game.Services.Triggers.PendingCount.Should().Be(1, "an artifact enchantment qualifies once");
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(1);
        game.Bob.Zones.Hand.Count.Should().Be(0);
    }

    [Fact]
    public async Task TheGrantedDrawReplaysFromTheCombatStack()
    {
        const int seed = 6631;
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var attack = await Until(game, prompts.Reader, prompt => prompt.AttackOptions is not null);
        await Submit(game, attack, new DeclareAttackersCommand([new(Of(game.Alice, Archive).InstanceId, game.Bob.Id)]));
        var draw = await Until(game, prompts.Reader, prompt => IsCombatPriority(game, prompt) && game.LiveStack.Count == 1);
        var before = game.Alice.Zones.Hand.Count;
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        // The replay has already submitted the prefix of prompts from the save.
        var restored = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (replayPrompts.Reader.TryRead(out var next)) restored = next;
        IsCombatPriority(replay, restored).Should().BeTrue();
        replay.LiveStack.Count.Should().Be(1);
        replay.Alice.Zones.Hand.Count.Should().Be(before);
        await Submit(replay, restored, new PassPriorityCommand());
        await Until(replay, replayPrompts.Reader, prompt => IsCombatPriority(replay, prompt) && replay.LiveStack.Count == 0);
        replay.Alice.Zones.Hand.Count.Should().Be(before + 1);

        game.Alice.Zones.Hand.Count.Should().Be(before);
        await Submit(game, draw, new PassPriorityCommand());
        await Until(game, prompts.Reader, prompt => IsCombatPriority(game, prompt) && game.LiveStack.Count == 0);
        game.Alice.Zones.Hand.Count.Should().Be(before + 1);

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(Battlefield: [Bello, Archive]), new Seat()).Facade;
        }

        static bool IsCombatPriority(GameFacade facade, PromptDto prompt) => facade.CurrentPhase == StepStateType.CombatDamage
            && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ProductionAdmitsBelloAsACommander(int seats)
    {
        var cards = EmbeddedCardRepository.Shared;
        DeckListEntry[] deck = [new(Bello, 1, IsCommander: true), new("Forest", 49), new("Mountain", 50)];
        DeckCheck.Problems(deck, [], GameFormat.Commander, cards, seats).Should().BeEmpty();
        var setup = Enumerable.Range(1, seats).Select(i => SeatSetup.FromDeckList($"Seat {i}", deck, cards)).ToArray();
        using var game = GameFacade.Create(new GameSetup(setup, cards, new GameOptions { Format = GameFormat.Commander }));
        game.Seats.Should().HaveCount(seats).And.OnlyContain(player => player.Zones.Command.Count == 1);
        foreach (var seat in game.Seats) seat.Zones.Command.GetCards().Should().ContainSingle().Which.Name.Should().Be(Bello);
    }

    private static Permanent Of(Player player, string name) => (Permanent)player.Zones.Battlefield.GetCards().Single(c => c.Name == name);

    private static async Task<PromptDto> Until(GameFacade game, ChannelReader<PromptDto> prompts, Func<PromptDto, bool> stop)
    {
        while (true)
        {
            var prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (stop(prompt)) return prompt;
            await Submit(game, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        }
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
