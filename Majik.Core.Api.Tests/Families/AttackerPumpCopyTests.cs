using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Stack;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.AttackerPumpInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackerPumpCopyTests
{
    /// <summary>A copy still names the attacker of its event, whoever controls the copy (CR 707.10, 608.2h).</summary>
    [Theory]
    [InlineData("Shared Animosity", 1, 0)]
    [InlineData("Fervent Charge", 2, 2)]
    public async Task ACopiedFiringGivesTheSameAttackerTheBonusAgain(string card, int power, int toughness)
    {
        using var game = Table(4);
        game.Place(game.Alice, card);
        var (first, second) = (Put(game, game.Alice, CardSubtype.Warrior), Put(game, game.Alice, CardSubtype.Warrior));
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice, (first, game.Bob), (second, game.Carol));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        var stack = game.Services.Stack;
        var entries = stack.TargetableEntries().OfType<StackEntry>().Where(entry => entry.Object is TriggeredAbility).ToArray();
        Assert.Equal(2, entries.Length);
        using (game.Game.EnterScope())
        {
            var copy = OntoTheStack.TryCopyTrigger(stack, entries[0], game.Players[3], game.Services.EventBus);
            Assert.NotNull(copy);
            Assert.Same(game.Players[3], copy.Controller);
        }

        await game.ResolveAsync();

        Assert.True(stack.IsEmpty);
        Assert.Equal([1 + power, 1 + 2 * power], new[] { first, second }.Select(card => card.GetEffectivePower()).Order());
        Assert.Equal([4 + toughness, 4 + 2 * toughness], new[] { first, second }.Select(card => card.GetEffectiveToughness()).Order());
    }
}
