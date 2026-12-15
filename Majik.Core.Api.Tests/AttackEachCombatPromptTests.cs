using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

public partial class CombatDeclarationInAGameTests
{
    [Fact]
    public async Task ThePrintedRequirementRefusesOmissionBeforeTheCreatureAttacksOnce()
    {
        var attacks = new List<CreatureAttacksEvent>();
        var (table, run) = await Play(new Seat(Battlefield: ["Crazed Goblin"]), new Seat(),
            aliceAttack: _ => [], aliceFallback: next =>
            {
                Assert.Empty(attacks);
                Assert.False(((Permanent)next.In(next.Alice, ZoneType.Battlefield, "Crazed Goblin")).IsTapped);
                return Attack(next, "Crazed Goblin");
            }, setup: next => next.Facade.EventBus.Subscribe<CreatureAttacksEvent>(attacks.Add));

        Assert.Empty(run.Problems);
        Assert.Contains("Illegal attack", Assert.Single(run.Refusals));
        Assert.Equal(1, run.AttackPrompt!.RequirementsToObey);
        Assert.True(Assert.Single(run.AttackPrompt.AttackOptions!).MustAttack);
        Assert.Single(attacks);
        Assert.Equal(19, table.Bob.LifeTotal);
    }
}
