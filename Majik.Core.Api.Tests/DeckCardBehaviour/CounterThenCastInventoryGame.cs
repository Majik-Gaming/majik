using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>The entry resolves and asks about a card only when a spell is still on the stack (CR 603.3d, 608.2g).</summary>
internal static class CounterThenCastInventoryGame
{
    internal static bool Applies(string name) =>
        NamedCardFactory.DeclaredDefinitionOf(name)?.Faces.Any(face => face.Abilities.OfType<TriggeredAbilityDef>().ToArray()
            is [{ When: TriggerDef.EntersSelf, Effect: EffectDef.CounterThenCast }]) == true;

    internal static async Task<(ZoneType Destination, bool Asked)> Play(string name, bool bounceSource)
    {
        const string targetName = "Grizzly Bears";
        const string bounceName = "Boomerang";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var lands = KeywordLines.LandsFor(row.ManaCost!, x: 0);
        var table = LiveTable.Create(
            new Seat(Hand: [name, bounceName], Battlefield: [.. lands, "Island", "Island"]),
            new Seat(Hand: [targetName], Battlefield: ["Forest", "Forest"]));
        using var facade = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, name);
        var bounce = table.In(table.Alice, ZoneType.Hand, bounceName);
        var target = table.In(table.Bob, ZoneType.Hand, targetName);
        table.YesNoAnswer = false;
        var asked = false;
        var resolved = false;
        var sourceCast = false;
        bool FromSource(object? entry) => entry is ITriggeredAbility ability && ReferenceEquals(ability.Source, source);
        table.Observe = prompt => asked |= prompt.PlayerId == table.Alice.Id
            && FromSource(facade.LiveStack.CurrentlyResolving)
            && prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand));
        facade.EventBus.Subscribe<StackObjectResolvedEvent>(entry => resolved |= FromSource(entry.StackObject));

        await table.RunAsync(Alice, Bob, firstPlayerSlot: 1);

        Assert.Empty(table.Problems);
        Assert.True(resolved);
        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.Equal(bounceSource ? ZoneType.Hand : ZoneType.Battlefield, source.Zone);
        if (bounceSource) Assert.Equal(ZoneType.Graveyard, bounce.Zone);
        return (target.Zone, asked);

        GameCommand? Alice(PromptDto prompt)
        {
            var castable = prompt.LegalActions?.CastableCardIds;
            if (!sourceCast && target.Zone == ZoneType.Stack && castable?.Contains(source.InstanceId) == true)
            {
                sourceCast = true;
                return LiveTable.Cast(source);
            }
            if (!bounceSource || !FromSource(facade.LiveStack.Top) || castable?.Contains(bounce.InstanceId) != true) return null;
            table.TargetOrder.Enqueue(source.InstanceId);
            return LiveTable.Cast(bounce);
        }

        GameCommand? Bob(PromptDto prompt) => prompt.LegalActions?.CastableCardIds.Contains(target.InstanceId) == true
            ? LiveTable.Cast(target)
            : null;
    }
}
