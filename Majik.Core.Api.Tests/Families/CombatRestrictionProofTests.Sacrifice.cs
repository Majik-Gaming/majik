using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatRestrictionProofTests
{
    private static bool IsSacrificeDamageRestriction(FoundLine line) =>
        Family.Define(line.Reading) is { } definitions
        && definitions.Any(ability => ability is ActivatedAbilityDef { Effect: EffectDef.Sequence { Steps:
            [EffectDef.DealDamage { Amount: QuantityDef.Fixed }, EffectDef.RestrictCombat] } } activation
            && activation.Costs.Any(cost => cost is CostDef.Sacrifice { Noun: "a creature or enchantment" }));

    private static async Task PlaySacrificeDamageRestriction(string name, IReadOnlyList<FoundLine> lines)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name);
        var fodder = game.Place(you, "Grizzly Bears");
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        var other = (Permanent)game.Place(game.Bob, "Hill Giant");
        source.ClearSummoningSickness();
        var line = Assert.Single(lines, IsSacrificeDamageRestriction);
        var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(Family.Define(line.Reading)!.Value));
        var damage = Assert.IsType<EffectDef.DealDamage>(Assert.IsType<EffectDef.Sequence>(frame.Effect).Steps[0]);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), ability => ability.Definition == frame);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.Script(you).QueueChoice(legal => [Assert.Single(legal, card => ReferenceEquals(card, fodder))]);
        CombatRestrictionGames.PayMana(game, you, line.Text[..line.Text.IndexOf(':')]);

        Assert.True(await game.ActivateAsync(you, ability, target));
        Assert.True(source.IsTapped);
        Assert.Same(fodder, Assert.Single(sacrifices).SacrificedCard);
        await game.ResolveAsync();

        Assert.Equal(Assert.IsType<QuantityDef.Fixed>(damage.Amount).Value, target.MarkedDamage);
        Assert.True(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBlock));
        Assert.False(game.Services.Effects.HasRestriction(other, CombatRestriction.CannotBlock));
    }
}
