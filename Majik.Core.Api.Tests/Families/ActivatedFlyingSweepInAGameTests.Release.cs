using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ActivatedFlyingSweepInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(ActivatedFlyingSweepFamily.FamilyName);

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayPrintedSweep);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryPrintedSweepHitsItsCurrentCreatureGroup(string name) => PlayPrintedSweep(name);

    // CR 602.2b, 608.2c: pay the cost before checking who flies at resolution.
    // "Each other" excludes the source, even when it gains or loses flying in response.
    private static async Task PlayPrintedSweep(string name)
    {
        foreach (var line in Family.LinesOf(name))
        foreach (var sourceFlies in new[] { false, true })
        {
            var effect = Assert.IsType<ActivatedAbilityDef>(Assert.Single(Family.Define(line.Reading)!.Value));
            var cost = Assert.IsType<CostDef.Mana>(Assert.Single(effect.Costs)).Cost;
            var amount = Assert.IsType<QuantityDef.Fixed>(Assert.IsType<EffectDef.DealDamage>(effect.Effect).Amount).Value;
            var hitsFlying = line.Text.EndsWith(" with flying.", StringComparison.Ordinal);
            var excludesSource = line.Text.Contains(" each other creature ", StringComparison.Ordinal);
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var source = (Permanent)game.Place(game.Alice, name);
            var grounded = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
            var lifted = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
            var noncreature = (Permanent)game.Place(game.Bob, "Sol Ring");
            var hits = game.Record<DamageDealtEvent>();

            var activation = Assert.Single(source.EffectiveAbilities.OfType<ActivatedAbility>(), ability => Equals(ability.Definition, effect));
            game.AddMana(game.Alice, cost);
            Assert.True(await game.ActivateAsync(game.Alice, activation));
            Assert.True(game.Alice.ManaPool.IsEmpty);
            Assert.Empty(hits);
            game.Services.Effects.Register(AbilityEffects.Grant(lifted, "Flying"));
            if (sourceFlies) game.Services.Effects.Register(AbilityEffects.Grant(source, "Flying"));
            else game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(source, "Flying"));
            await game.ResolveAsync();

            var expected = new List<Permanent> { hitsFlying ? lifted : grounded };
            if (!excludesSource && sourceFlies == hitsFlying) expected.Add(source);
            hits.Select(hit => hit.TargetCard).Should().BeEquivalentTo(expected);
            Assert.All(hits, hit => { Assert.Same(source, hit.SourceCard); Assert.Equal(amount, hit.Amount); });
            Assert.Equal(0, noncreature.MarkedDamage);
        }
    }
}
