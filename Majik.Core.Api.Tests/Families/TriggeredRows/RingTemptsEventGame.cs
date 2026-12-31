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

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var opponent = game.Game.Players.First(seat => seat != you);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        Creature(game, opponent);
        await Tempt(opponent);
        Assert.DoesNotContain(firings, firing => firing.Ability.Source == source);

        if (head == Choice) Creature(game, you);
        await Tempt(you);
        var assert = watch();
        await game.ResolveAsync();
        assert(1);

        async ValueTask Tempt(Player player)
        {
            using var scope = game.Game.EnterScope();
            await TemptAction.RunAsync(player, ResolutionContext.For(player, null, null, null, default));
        }
    }
}
