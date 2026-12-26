using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.Families;

public sealed class ArtifactAnimationProof : WholeLineProof<ArtifactAnimationFamily>
{
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Animation fixture", TypeLine = "Artifact", Layout = "normal", OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts["original"] = Frame(node);

    private ActivatedAbilityDef Frame(LineReading node) => (ActivatedAbilityDef)Family.Define(node)!.Value[0];

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        var fixture = CardDefinition.Artifact("Animation fixture", "{0}");
        if (!omitLine) fixture.WithAbility(Frame(node));
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(fixture, you));
        scene.Facts["source"] = source;
        var original = (ActivatedAbilityDef)scene.Facts["original"]!;
        game.AddMana(you, ((CostDef.Mana)original.Costs[0]).Cost);
        var ability = source.Abilities.OfType<ActivatedAbility>().SingleOrDefault();
        if (ability is not null) await game.ActivateAsync(you, ability);
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var source = (Permanent)scene.Facts["source"]!;
        var original = (ActivatedAbilityDef)scene.Facts["original"]!;
        var animation = (EffectDef.AnimateSelf)original.Effect;
        CurrentCharacteristics.HasType(source, CardType.Artifact).Should().BeTrue();
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeTrue();
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((animation.Power, animation.Toughness));
        scene.Game.Services.Effects.EffectiveColors(source).Should().BeEquivalentTo(animation.Colors);
        CreatureTypes.AllSubtypes.Where(type => CurrentCharacteristics.HasSubtype(source, type)).Should().BeEquivalentTo(animation.Subtypes);
        foreach (var keyword in animation.Keywords) source.HasEffectiveKeyword(keyword).Should().BeTrue();
        scene.You.ManaPool.Total.Should().Be(0);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var animation = (EffectDef.AnimateSelf)Frame(node).Effect;
        var printed = $"becomes a {DefinitionLiterals.Number(animation.Power)}/";
        yield return node with
        {
            Parameters = node.Parameters.Replace(printed,
                $"becomes a {DefinitionLiterals.Number(animation.Power + 1)}/", StringComparison.Ordinal),
        };
        yield return node with { Parameters = "{1}" + node.Parameters };
    }
}
