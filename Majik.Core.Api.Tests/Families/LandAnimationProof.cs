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

namespace Majik.Core.Api.Tests.Families;

public sealed class LandAnimationProof : WholeLineProof<LandAnimationFamily>
{
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Animation fixture", TypeLine = "Land", OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts["original"] = Frame(node);

    private ActivatedAbilityDef Frame(LineReading node) => (ActivatedAbilityDef)Family.Define(node)!.Value[0];

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        var fixture = CardDefinition.Land("Animation fixture");
        if (!omitLine) fixture.WithAbility(Frame(node));
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(fixture, you));
        scene.Facts["source"] = source;
        var original = (ActivatedAbilityDef)scene.Facts["original"]!;
        CombatRestrictionGames.PayMana(game, you, ((CostDef.Mana)original.Costs[0]).Cost);
        if (source.Abilities.OfType<ActivatedAbility>().SingleOrDefault() is { } ability)
            await game.ActivateAsync(you, ability);
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var source = (Permanent)scene.Facts["source"]!;
        var animation = (EffectDef.AnimateSelf)((ActivatedAbilityDef)scene.Facts["original"]!).Effect;
        CurrentCharacteristics.HasType(source, CardType.Land).Should().BeTrue();
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeTrue();
        CurrentCharacteristics.HasType(source, CardType.Artifact).Should().Be(animation.AddedTypes.Contains(CardType.Artifact));
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((animation.Power, animation.Toughness));
        scene.Game.Services.Effects.EffectiveColors(source).Should().BeEquivalentTo(animation.Colors);
        CreatureTypes.AllSubtypes.Where(type => CurrentCharacteristics.HasSubtype(source, type)).Should()
            .BeEquivalentTo(animation.AllCreatureTypes ? CreatureTypes.AllSubtypes : animation.Subtypes);
        foreach (var keyword in animation.Keywords) source.HasEffectiveKeyword(keyword).Should().BeTrue();
        scene.You.ManaPool.Total.Should().Be(0);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var power = ((EffectDef.AnimateSelf)Frame(node).Effect).Power;
        yield return node with
        {
            Parameters = node.Parameters.Replace($"becomes a {DefinitionLiterals.Number(power)}/",
                $"becomes a {DefinitionLiterals.Number(power + 1)}/", StringComparison.Ordinal),
        };
        yield return node with { Parameters = "{1}" + node.Parameters };
    }
}
