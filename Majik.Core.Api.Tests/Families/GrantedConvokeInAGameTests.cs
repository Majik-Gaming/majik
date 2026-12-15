using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GrantedConvokeInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates("Chief Engineer", 1)]
    public async Task ChiefEngineerGrantsConvokeToItsControllersArtifactSpells(bool borrowed)
    {
        using var game = new TestGame();
        var chief = (Permanent)await game.EnterAsync(borrowed ? game.Bob : game.Alice, "Chief Engineer");
        if (borrowed) game.Services.Effects.Register(ControlEffects.Gain(chief, game.Alice));
        var artifact = game.Place(game.Alice, "Bonesplitter", ZoneType.Hand);
        var creature = game.Place(game.Alice, "Savannah Lions", ZoneType.Hand);
        var opponentsArtifact = game.Place(game.Bob, "Bonesplitter", ZoneType.Hand);
        var opponentsCreature = (Permanent)game.Place(game.Bob, "Savannah Lions");

        (await game.CastAsync(game.Alice, creature)).Should().BeFalse("the grant applies to artifact spells");
        game.SetTurn(game.Bob);
        (await game.CastAsync(game.Bob, opponentsArtifact)).Should().BeFalse("the grant follows Chief Engineer's controller");
        opponentsCreature.IsTapped.Should().BeFalse();

        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueChoice(options =>
        {
            options.Should().ContainSingle().Which.Should().BeSameAs(chief);
            return [chief];
        });
        (await game.CastAsync(game.Alice, artifact)).Should().BeTrue("CR 611.3a, 613.1f, 702.51a");
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        chief.IsTapped.Should().BeTrue();
        await game.ResolveAsync();
        artifact.Zone.Should().Be(ZoneType.Battlefield);

        var spare = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = game.Place(game.Alice, "Bonesplitter", ZoneType.Hand);
        ScenarioKit.Leave(game, chief, ZoneType.Exile);
        (await game.CastAsync(game.Alice, second)).Should().BeFalse("the static grant ends when its source leaves");
        spare.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task LosingTheGrantDuringManaProductionPreventsTheChosenTap()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Etherium Sculptor"], Battlefield: ["Chief Engineer", "Memnite"]), new Seat());
        using var facade = table.Facade;
        var chief = table.In(table.Alice, ZoneType.Battlefield, "Chief Engineer");
        var payer = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Memnite");
        var spell = table.In(table.Alice, ZoneType.Hand, "Etherium Sculptor");
        var blue = ManaCost.Parse("{U}");
        var source = new Artifact("Mana source that removes the grant", "{0}");
        source.ChangeOwner(table.Alice);
        source.AddAbility(new ManaAbility(source, table.Alice, () =>
        {
            facade.Zones.MoveCard(chief, ZoneType.Battlefield, ZoneType.Exile);
            return blue;
        }, printedManaGenerated: blue));
        table.PlaceBuilt(table.Alice, source);
        table.ChoiceAnswer = prompt => prompt.Label?.StartsWith("Convoke:", StringComparison.Ordinal) == true
            ? new ChoiceCommand(prompt.ChoiceView!.Kind, [payer.InstanceId])
            : null;
        table.ManaAnswer = _ => new ChooseManaCommand([source.InstanceId]);
        var reversals = new List<CastReversedEvent>();
        facade.EventBus.Subscribe<CastReversedEvent>(reversals.Add);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        reversals.Should().ContainSingle().Which.Reason.Should().Contain("lost convoke before payment");
        spell.Zone.Should().Be(ZoneType.Hand);
        payer.IsTapped.Should().BeFalse();
    }
}
