using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SelfKeywordGrantProofTests
{
    [Fact]
    public async Task AnOpponentCannotActivateTheAbilityThroughTheFacade()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Swarm]), new Seat(Battlefield: ["Swamp"]));
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Swarm);
        var activation = Ability(source, Reading());
        var attempted = false;
        await table.RunAsync(_ => null, bob: prompt =>
        {
            if (attempted || prompt.PlayerId != table.Bob.Id || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return null;
            attempted = true;
            return new ActivateAbilityCommand(source.InstanceId, activation.Id);
        });
        attempted.Should().BeTrue();
        table.Problems.Should().ContainSingle().Which.Should().StartWith("ActivateAbilityCommand rejected");
        ((Permanent)table.In(table.Bob, ZoneType.Battlefield, "Swamp")).IsTapped.Should().BeFalse();
        CombatAbilities.HasDeathtouch(source).Should().BeFalse();
    }

    [Theory]
    [InlineData("Death-Hood Cobra", "Deathtouch", "Forest", 2, true)]
    [InlineData("Death-Hood Cobra", "Deathtouch", "Forest", 2, false)]
    [InlineData(Keeper, RedProtection, "Mountain", 1, true)]
    [InlineData(Keeper, RedProtection, "Mountain", 1, false)]
    public async Task TheSelectedGrantReplaysWithTheSameSourceThroughCleanup(
        string name, string keyword, string land, int landCount, bool pending)
    {
        LiveTable Position() => LiveTable.Create(
            new Seat(Battlefield: [name, .. Enumerable.Repeat(land, landCount)]), new Seat());
        var table = Position();
        using var facade = table.Facade;
        var card = (Permanent)table.In(table.Alice, ZoneType.Battlefield, name);
        var activation = Ability(card, Reading(name, keyword));
        card.Abilities.OfType<ActivatedAbility>().Where(item => item != activation)
            .Should().NotContain(item => item.Label == activation.Label);
        SelfKeywordGrantProof.HasGrant(card, keyword).Should().BeFalse();
        CombatAbilities.HasReach(card).Should().BeFalse();
        GameSnapshot? saved = null;
        GameSnapshot? afterCleanup = null;
        table.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (facade.CurrentTurn == 2)
            {
                afterCleanup ??= facade.SaveSnapshot();
                SelfKeywordGrantProof.HasGrant(card, keyword).Should().BeFalse();
            }
            if (saved is not null || prompt.PlayerId != table.Alice.Id || !table.IsMain
                || table.StackCount != (pending ? 1 : 0) || SelfKeywordGrantProof.HasGrant(card, keyword) == pending) return;
            var paid = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(item => item.Name == land).ToArray();
            if (paid.Length != landCount || paid.Any(land => !land.IsTapped)) return;
            saved = facade.SaveSnapshot();
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(card.InstanceId, activation.Id)), maxTurns: 2);
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        afterCleanup.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var rebuilt = restored.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(item => item.Name == name);
        rebuilt.Ref.Incarnation.Should().Be(card.Ref.Incarnation);
        restored.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(item => item.Name == land)
            .Should().HaveCount(landCount).And.OnlyContain(land => land.IsTapped);
        SelfKeywordGrantProof.HasGrant(rebuilt, keyword).Should().Be(!pending);
        CombatAbilities.HasReach(rebuilt).Should().BeFalse();
        var stack = restored.LiveStack.GetAll();
        if (pending)
            stack.Should().ContainSingle().Which.Should().BeAssignableTo<IActivatedAbility>().Which.Source.Should().BeSameAs(rebuilt);
        else stack.Should().BeEmpty();

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = restored.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var seat = restored.Seats.Single(player => restored.RemoteAgentOf(player.Id).HasPending).Id;
        GameCommand answer = new PassPriorityCommand();
        while (restored.CurrentTurn == 1)
        {
            await restored.SubmitAsync(answer with { PlayerId = seat }).WaitAsync(HangGuard.Bound);
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (restored.CurrentTurn == 1 && restored.CurrentPhase == StepStateType.End)
                SelfKeywordGrantProof.HasGrant(rebuilt, keyword).Should().BeTrue();
            CombatAbilities.HasReach(rebuilt).Should().BeFalse();
            seat = next.PlayerId;
            answer = next.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)) ? new DeclareAttackersCommand([]) : new PassPriorityCommand();
        }
        SelfKeywordGrantProof.HasGrant(rebuilt, keyword).Should().BeFalse();
        restored.LiveStack.GetAll().Should().BeEmpty();
        restored.SaveSnapshot().Log.Select(entry => entry.Command.GetType())
            .Should().Equal(afterCleanup!.Log.Select(entry => entry.Command.GetType()));
    }
}
