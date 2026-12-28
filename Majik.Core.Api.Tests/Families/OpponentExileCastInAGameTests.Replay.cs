using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OpponentExileCastInAGameTests
{
    private const int Seed = 352984461;
    private const string CastPrompt = "Choose an instant or sorcery spell to cast for free";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplayPreservesThePendingChoiceAndSeededPlacement(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position(seats);
        using var live = table.Facade;
        GameSnapshot? saved = null;
        PromptDto? original = null;
        string? pending = null, resolved = null;
        table.ChoiceAnswer = prompt => IsCastChoice(prompt) ? Select(prompt, cast: true) : null;
        table.Observe = prompt =>
        {
            if (IsCastChoice(prompt))
            {
                original = prompt;
                pending = Fingerprint(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                resolved ??= Fingerprint(live);
        };
        await table.RunAsync(table.InMain(() => Activate(table)));

        Assert.Empty(table.Problems);
        Assert.NotNull(original);
        Assert.NotNull(saved);
        Assert.NotNull(resolved);
        var serialized = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var parent = Fingerprint(live);
        foreach (var cast in new[] { true, false })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(serialized, () => Position(seats).Facade,
                facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var prompt = await Next();
            Assert.Equal(pending, Fingerprint(replay));
            Assert.True(IsCastChoice(prompt));
            Assert.Equal(original.ChoiceOptions!.Select(option => (option.Id, option.Label)),
                prompt.ChoiceOptions!.Select(option => (option.Id, option.Label)));

            await replay.SubmitAsync(Select(prompt, cast)).WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), (await Next()).ExpectedKinds);
            Assert.Equal(cast, resolved == Fingerprint(replay));
            Assert.Equal(parent, Fingerprint(live));

            async Task<PromptDto> Next()
            {
                var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                while (prompts.Reader.TryRead(out var later)) next = later;
                return next;
            }
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ADepartingTargetCannotLeaveACastOfferBehind(int seats, bool during)
    {
        var table = Position(seats);
        using var live = table.Facade;
        var target = live.Seats[^1];
        Task? departure = null;
        PromptDto? retired = null;
        var casts = new List<SpellCastEvent>();
        live.EventBus.Subscribe<SpellCastEvent>(casts.Add);
        table.CancelPrompt = prompt => ReferenceEquals(retired, prompt);
        table.Observe = prompt =>
        {
            if (departure is not null) return;
            if (during ? !IsCastChoice(prompt) : live.LiveStack.Top is not StackActivation) return;
            retired = prompt;
            departure = live.ConcedeAsync(target.Id);
        };

        await table.RunAsync(table.InMain(() => Activate(table)));

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(target.HasLost);
        Assert.Empty(casts);
        Assert.Equal(during ? 1 : 0, table.Prompts.Count(IsCastChoice));
    }

    [Fact]
    public async Task CancelingTheCastPutsTheOfferedCardBackWithTheRest()
    {
        var table = Position(2, "Lightning Bolt");
        using var live = table.Facade;
        var target = live.Seats[^1];
        var casts = new List<SpellCastEvent>();
        live.EventBus.Subscribe<SpellCastEvent>(casts.Add);
        var castOffered = false;
        table.ChoiceAnswer = prompt =>
        {
            if (!IsCastChoice(prompt)) return null;
            castOffered = true;
            return Select(prompt, cast: true);
        };
        table.CancelAt = prompt => castOffered && prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand));
        var returned = new List<ICard>();
        live.EventBus.Subscribe<Majik.Core.Events.CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Exile && move.ToZone == ZoneType.Library) returned.Add(move.Card);
        });

        await table.RunAsync(table.InMain(() => Activate(table)));

        Assert.Empty(table.Problems);
        Assert.Empty(casts);
        Assert.Equal(4, returned.Count);
        Assert.All(returned, card => Assert.Same(target, card.Owner));
        Assert.Single(table.Prompts, IsCastChoice);
    }

    private static LiveTable Position(int seats, string name = "Divination")
    {
        var mine = new Seat(Battlefield: [Uhura, "Forest", "Island", "Mountain", "Plains"]);
        var target = new Seat(Library: [.. Enumerable.Repeat(name, 18)], Wastes: 0);
        var table = seats == 2 ? LiveTable.Create(mine, target) : LiveTable.Create(mine, new Seat(), new Seat(), target);
        table.TargetAnswer = prompt =>
        {
            if (prompt.PlayerCandidates is not { Count: > 0 } candidates) return null;
            Assert.DoesNotContain(candidates, candidate => candidate.Id == table.Alice.Id);
            Assert.Equal(seats - 1, candidates.Count);
            return new ChooseTargetsCommand([table.Facade.Seats[^1].Id]);
        };
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        return table;
    }

    private static ActivateAbilityCommand Activate(LiveTable table)
    {
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Uhura);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        return new ActivateAbilityCommand(source.InstanceId, ability.Id);
    }

    private static ChoiceCommand Select(PromptDto prompt, bool cast) =>
        new(prompt.ChoiceView!.Kind, cast ? [prompt.ChoiceOptions![0].Id] : []) { PlayerId = prompt.PlayerId };

    private static bool IsCastChoice(PromptDto prompt) => prompt.Label == CastPrompt;

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
