using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatRestrictionProof
{
    private async Task PlayAnimation(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        var land = PartitionOf((LineReading)scene.Facts["original"]!) == CombatRestrictionThisTurnFamily.LandAnimationPartition;
        var fixture = land ? CardDefinition.Land("Restriction fixture") : CardDefinition.Artifact("Restriction fixture", "{0}");
        if (!omitLine) fixture.WithAbility(Family.Define(node)!.Value[0]);
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(fixture, you));
        scene.Facts["subject"] = source;
        scene.Facts["bystander"] = (Permanent)game.Place(you, "Grizzly Bears");
        game.AddMana(you, land ? "{1}{U}{B}" : "{U}{B}");
        if (source.Abilities.OfType<ActivatedAbility>().SingleOrDefault() is { } activation)
            await game.ActivateAsync(you, activation);
        await game.ResolveAsync();
    }

    private static void CheckAnimation(Scene scene)
    {
        var source = (Permanent)scene.Facts["subject"]!;
        var bystander = (Permanent)scene.Facts["bystander"]!;
        var effects = scene.Game.Services.Effects;
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeTrue();
        var land = CurrentCharacteristics.HasType(source, CardType.Land);
        CurrentCharacteristics.HasType(source, CardType.Artifact).Should().Be(!land);
        CurrentCharacteristics.HasSubtype(source, land ? CardSubtype.Elemental : CardSubtype.Horror).Should().BeTrue();
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((land ? 3 : 2, 2));
        effects.EffectiveColors(source).Should().BeEquivalentTo([ManaColor.Blue, ManaColor.Black]);
        effects.HasRestriction(source, CombatRestriction.CannotBeBlocked).Should().BeTrue();
        effects.HasRestriction(bystander, CombatRestriction.CannotBeBlocked).Should().BeFalse();
        scene.You.ManaPool.Total.Should().Be(0);
    }
}
