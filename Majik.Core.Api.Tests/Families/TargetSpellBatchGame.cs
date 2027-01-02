using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 202.3e, 608.2h: token batches take the announced X of the targeted spell, even after it leaves.</summary>
internal static class TargetSpellBatchGame
{
    internal static async Task<Card> CastTarget(TestGame game, Player player, int x)
    {
        game.SetTurn(player);
        game.Script(player).QueueX(x);
        return await ScenarioKit.Cast(game, player, "Stonecoil Serpent", x.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static async Task<Card> CastCounter(TestGame game, CardEntity row, Player caster, Player owner)
    {
        game.AddMana(caster, SpellLines.Mana(row.ManaCost));
        game.Script(caster).QueueTargets([game.Services.Stack.GetAll().Last()]);
        if (caster == owner)
        {
            var spell = game.Place(caster, row.Name, ZoneType.Hand);
            (await game.CastAsync(caster, spell)).Should().BeTrue(CardImplementation.RefusalOf(spell)?.Reason);
            return spell;
        }

        var owned = game.Place(owner, row.Name, ZoneType.Exile);
        ExilePlayPermission.Grant(owned, caster, PermittedCastPrice.ItsManaCost);
        var way = PlayPermissions.Casts(caster, game.Players, caster, 1).Single(w => w.Card == owned).Cost;
        (await game.ActAsync(caster, new PriorityAction.CastSpell(owned, [], AlternativeCost: way))).Should().BeTrue();
        return owned;
    }

    internal static async Task Plays(CardEntity row, string paragraph, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var caster = variant == Variant.Copy ? table.Owner : table.You;
        var foe = game.Players.Last(player => player != caster);
        var target = await CastTarget(game, foe, 3);
        var originalTarget = game.Services.Stack.GetAll().Single();
        await CastCounter(game, row, caster, variant == Variant.ControlChange ? table.Owner : caster);
        var before = new TargetControllerSpellGame.Before(game);
        var debt = TargetControllerSpellGame.Owed(paragraph);
        Card? newTarget = null;
        if (variant == Variant.Copy)
        {
            var original = game.Services.Stack.GetAll().Single(entry => entry != originalTarget);
            newTarget = await ScenarioKit.Cast(game, foe, "Opt", "U");
            var retarget = game.Services.Stack.Top!;
            game.Script(table.You).QueueTargets([original]);
            game.Script(table.You).QueueTargets([retarget]);
            await ScenarioKit.Cast(game, table.You, ScenarioKit.SpellCopier, "RR");
        }
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Graveyard);
        if (newTarget is not null) newTarget.Zone.Should().Be(ZoneType.Graveyard);
        TargetControllerSpellGame.Paid(game, before, debt, caster, 3, otherCreator: newTarget is null ? null : table.You,
            otherCount: newTarget is null ? 0 : 1);
    }

    internal static async Task TargetCountered(TestGame game, CardEntity row)
    {
        var target = await CastTarget(game, game.Bob, 3);
        var stackTarget = game.Services.Stack.GetAll().Single();
        await CastCounter(game, row, game.Alice, game.Alice);
        var before = new TargetControllerSpellGame.Before(game);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", stackTarget);
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Graveyard);
        foreach (var player in game.Players) before.NewFor(player).Should().BeEmpty();
    }
}
