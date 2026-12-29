using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedArtifactAnimationInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayAnimation);

    public static TheoryData<string> AnimationCards() => Plain.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(AnimationCards))]
    public Task EveryPrintedAnimationPaysChangesItsOwnSourceAndExpires(string name) => PlayAnimation(name);

    private static async Task PlayAnimation(string name)
    {
        if (Animations.Any(animation => animation.Name == name))
        {
            await new FixedArtifactAnimationInAGameTests().EveryCandidateCastsAndRunsItsPrintedLines(name);
            return;
        }
        var line = Assert.Single(Plain.LinesOf(name));
        var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(Plain.Define(line.Reading)!.Value));
        var animation = Assert.IsType<EffectDef.AnimateSelf>(frame.Effect);
        var cost = Assert.IsType<CostDef.Mana>(Assert.Single(frame.Costs)).Cost;
        foreach (var leaves in new[] { false, true })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var you = game.Alice;
            var source = (Permanent)game.Place(you, name);
            source.ClearSummoningSickness();
            var attached = await EquipIfApplicable(game, source);
            var ability = Assert.Single(source.EffectiveAbilities.OfType<ActivatedAbility>(),
                candidate => candidate.Definition is ActivatedAbilityDef { Effect: EffectDef.AnimateSelf });
            var outsider = (Permanent)game.Place(game.Bob, "Sol Ring");
            game.AddMana(you, cost);
            Assert.True(await game.ActivateAsync(you, ability));
            Assert.True(you.ManaPool.IsEmpty);
            Assert.False(source.IsEffectivelyCreature());
            if (leaves)
            {
                // CR 400.7: animate only the permanent that activated the ability.
                game.Leave(source, ZoneType.Exile);
                await game.EnterAsync(you, source);
            }
            await game.ResolveAsync();

            Assert.False(outsider.IsEffectivelyCreature());
            Assert.True(CurrentCharacteristics.HasType(source, CardType.Artifact));
            Assert.Equal(!leaves, source.IsEffectivelyCreature());
            if (leaves) continue;

            (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((animation.Power, animation.Toughness));
            game.Services.Effects.EffectiveColors(source).Should().BeEquivalentTo(animation.Colors);
            Assert.All(animation.Subtypes, subtype => Assert.Contains(subtype, source.GetEffectiveSubtypes()));
            Assert.All(animation.Keywords, keyword => Assert.True(source.HasEffectiveKeyword(keyword)));
            Assert.Null(source.AttachedTo); // CR 301.5c: a creature Equipment detaches as a state-based action.
            if (attached is not null)
                (attached.GetEffectivePower(), attached.GetEffectiveToughness()).Should().Be((2, 2));

            var printed = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!;
            if (printed.Contains("Creatures you control have trample.", StringComparison.Ordinal))
                Assert.True(source.HasEffectiveKeyword("Trample"));
            if (animation.Toughness > 2)
            {
                await ScenarioKit.Cast(game, game.Bob, "Shock", "R", source);
                await game.ResolveAsync();
                Assert.Equal(2, source.MarkedDamage);
            }
            var life = game.Bob.LifeTotal;
            game.Script(you).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
            await game.RunTurnAsync(you);
            Assert.Equal(life - (animation.Keywords.Contains("Double strike", StringComparer.OrdinalIgnoreCase) ? 2 : 1) * animation.Power, game.Bob.LifeTotal);
            Assert.True(source.HasType(CardType.Artifact));
            Assert.False(source.IsEffectivelyCreature());
            Assert.Equal(0, source.MarkedDamage);
        }
    }

    private static async Task<Permanent?> EquipIfApplicable(TestGame game, Permanent source)
    {
        if (source.EffectiveAbilities.OfType<EquipActivatedAbility>().SingleOrDefault() is not { } equip) return null;
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, equip.EquipCost.ToBraceString());
        Assert.True(await game.ActivateAsync(game.Alice, equip, bearer));
        await game.ResolveAsync();
        Assert.Same(bearer, source.AttachedTo);
        return bearer;
    }
}
