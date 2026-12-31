using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RingTemptsEventGame : TriggerEventGame
{
    private const string Completion = "Whenever the Ring tempts you";
    private const string Choice = "Whenever you choose a creature as your Ring-bearer";
    internal override string Id => "ring-tempts";
    internal override IReadOnlyList<string> Heads => [Completion, Choice];

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        words.Contains("the Ring tempts you", StringComparison.OrdinalIgnoreCase)
            ? "CR 603.2, 701.54d: this instruction causes the same trigger again." : null;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var opponent = game.Game.Players.First(seat => seat != you);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        await Tempt(opponent, Creature(game, opponent));
        Assert.DoesNotContain(firings, firing => firing.Ability.Source == source);

        await Tempt(you, Creature(game, you));
        var assert = watch();
        await game.ResolveAsync();
        assert(1);

        async ValueTask Tempt(Player player, Permanent bearer)
        {
            using var scope = game.Game.EnterScope();
            await TemptAction.RunAsync(player, ResolutionContext.For(player, null, null, null, default), _ => bearer);
        }
    }
}
