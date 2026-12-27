using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfCyclesEventGame : TriggerEventGame
{
    internal static bool HasTypedFrame(CardEntity card) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces is [var face]
        && face.Abilities.Any(static ability => ability is TriggeredAbilityDef { When: TriggerDef.SelfCycles });

    internal override string Id => "self-cycles";

    internal override string? CannotChangeSource => "CR 702.29a: the source was discarded from hand to cycle.";

    internal override bool ItNamesSource => true;
    internal override IReadOnlyList<string> Heads => [SelfCyclingInAGameTests.Head];
    internal override ZoneType SourceStartsIn => ZoneType.Hand;

    internal override void Prepare(CardDefinitionBuilder fixture) =>
        fixture.WithAbility(new CyclingDef(new CostDef.Mana("{0}")));

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        Assert.True(await game.ActivateAsync(you, SelfCyclingInAGameTests.Cycling(source)));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        var happened = watch();
        await SelfCyclingInAGameTests.ResolveNext(game, you);
        happened(1);
        await game.ResolveAsync();
    }
}
