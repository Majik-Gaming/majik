using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfEvolvesEventGame : TriggerEventGame
{
    internal const string Head = "Whenever this creature evolves";

    internal override string Id => SelfEvolvesRow.Name;
    internal override IReadOnlyList<string> Heads => [Head];
    internal override bool ItNamesSource => true;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        // An ordinary placement on the source does not evolve it (CR 702.100b).
        var waiting = game.Services.Triggers.PendingCount;
        CountersService.Add(source, CounterType.PlusOnePlusOne);
        Assert.Equal(waiting, game.Services.Triggers.PendingCount);
        CountersService.Remove(source, CounterType.PlusOnePlusOne);
        var evolve = Evolve.Build(source, you);
        source.AddAbility(evolve);
        game.Services.Triggers.RegisterTriggeredAbility(evolve);
        var entrant = CardDefinition.Creature("Fixture Large Entrant", "", 12, 12).Build();
        game.Enter(you, (Card)DefinitionBuild.Build(entrant, you));
        game.Services.Triggers.PutPendingTriggersOnStack(you);
        await CounterAbilityGame.ResolveTop(game);
        // The fixture's evolve has supplied the event. Measure only the queued effect, even
        // when it creates creatures large enough to evolve the fixture a second time.
        source.RemoveAbility(evolve);
        game.Services.Triggers.UnregisterTriggeredAbility(evolve);
        CountersService.Remove(source, CounterType.PlusOnePlusOne);
        var expected = watch();
        await game.ResolveAsync();
        expected(1);
    }
}
