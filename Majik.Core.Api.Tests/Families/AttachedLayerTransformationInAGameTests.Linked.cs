using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttachedLayerTransformationInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ArtifactFormKeepsArtifactSubtypesAndCommanderStatus(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats,
            commanders: [["Isamaru, Hound of Konda"], ["Ghalta, Primal Hunger"], ["Isamaru, Hound of Konda"], ["Isamaru, Hound of Konda"]]);
        game.SetTurn(game.Alice);
        using var scope = game.Game.EnterScope();
        var host = (Permanent)game.CommandersOf(game.Bob).Single();
        game.MoveOntoBattlefield(game.Bob, host);
        game.Services.Effects.Register(TypeEffects.AddType(host, CardType.Artifact));
        game.Services.Effects.Register(TypeEffects.AddSubtype(host, CardSubtype.Vehicle));
        game.Services.Effects.Register(TypeEffects.AddType(host, CardType.Land));
        game.Services.Effects.Register(AbilityEffects.Grant(host, "Flying"));

        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Darksteel Mutation", "CW", host);
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(host);

        var pure = LegacyBoard.Capture(game.Game).Compute()[host.Ref];
        pure.Types.Should().BeEquivalentTo([CardType.Creature, CardType.Artifact]);
        pure.Subtypes.Should().BeEquivalentTo([CardSubtype.Insect, CardSubtype.Vehicle]);
        CurrentCharacteristics.HasType(host, CardType.Land).Should().BeFalse();
        CurrentCharacteristics.HasType(host, CardType.Artifact).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(host, CardSubtype.Vehicle).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(host, CardSubtype.Dinosaur).Should().BeFalse();
        host.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
        game.Game.Commanders.IsCommander(host).Should().BeTrue();
        host.GetEffectiveColors().Should().BeEquivalentTo(pure.Colors);
        host.GetEffectiveColors().Should().ContainSingle().Which.Should().Be(ManaColor.Green);
        host.HasEffectiveKeyword("Flying").Should().BeFalse();
        host.HasEffectiveKeyword("Indestructible").Should().BeTrue();
        game.Services.Effects.Register(AbilityEffects.Grant(host, "Vigilance"));
        host.HasEffectiveKeyword("Vigilance").Should().BeTrue();
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(host, -1, -1));
        host.GetEffectiveToughness().Should().Be(0);
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Bob).QueueYesNo(false);
        game.CheckStateBasedActions();
        moves.Should().ContainSingle(move => move.Card == host && move.ToZone == ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Eye of Nidhogg", 3)]
    public async Task TheEyeReturnsWhenTheCreatureItEnchantsStopsBeingACreature(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        using var scope = game.Game.EnterScope();
        var skiff = (Permanent)game.Place(game.Alice, "Sky Skiff");
        game.Place(game.Alice, "Memnite");
        var crew = skiff.Abilities.OfType<ActivatedAbility>().Single(a => a.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true);
        (await game.ActivateAsync(game.Alice, crew)).Should().BeTrue();
        await game.ResolveAsync();
        var eye = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Eye of Nidhogg", "CCB", skiff);
        await game.ResolveAsync();
        eye.AttachedTo.Should().BeSameAs(skiff);
        skiff.Abilities.OfType<ActivatedAbility>().Should().Contain(ability => ability.Label == crew.Label);
        (skiff.GetEffectivePower(), skiff.GetEffectiveToughness()).Should().Be((4, 2));
        game.Game.GoaderIdsInTurnOrder(skiff).Should().ContainSingle().Which.Should().Be(game.Alice.Id);

        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(skiff, game.Bob)]));
        await game.RunTurnAsync(game.Alice);
        skiff.IsEffectivelyCreature().Should().BeFalse();
        await game.ResolveAsync();
        moves.Where(move => move.Card == eye).Select(move => (move.FromZone, move.ToZone)).Should().Equal(
            (ZoneType.Battlefield, ZoneType.Graveyard), (ZoneType.Graveyard, ZoneType.Hand));
        eye.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Eye of Nidhogg", 2)]
    public async Task TheEyeGoadsAnOpponentEvenIfTheHostLosesItsAbilities(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        using var scope = game.Game.EnterScope();
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        host.ClearSummoningSickness();
        var eye = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Eye of Nidhogg", "CCB", host);
        await game.ResolveAsync();
        game.Services.Effects.Register(AbilityEffects.LoseAll(host));
        host.Abilities.Should().BeEmpty();
        game.Game.GoaderIdsInTurnOrder(host).Should().ContainSingle().Which.Should().Be(game.Alice.Id);

        var attacks = game.Record<CreatureAttacksEvent>();
        game.SetAgent(game.Bob, new HeuristicBotAgent());
        await game.RunTurnAsync(game.Bob, turn: 2);
        attacks.Should().ContainSingle().Which.Attacker.Should().BeSameAs(host);
        if (seats == 4) game.Alice.LifeTotal.Should().Be(20);
        else game.Alice.LifeTotal.Should().Be(16);
        game.Leave(eye, ZoneType.Exile);
        game.Game.GoaderIdsInTurnOrder(host).Should().BeNull();
    }
}
