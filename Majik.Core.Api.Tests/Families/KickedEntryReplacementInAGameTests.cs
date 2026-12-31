using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class KickedEntryReplacementInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Desolation Angel")]
    [InlineData("Desolation Giant")]
    public async Task TheEntryUsesOneInstruction(string name)
    {
        foreach (var count in new[] { 2, 4 })
        {
            await Play(name, count, Variant.Plain);
            await Play(name, count, Variant.Copy);
            await Play(name, count, Variant.ControlChange);
            await Run(name, count, Variant.Plain, kicked: true, sourceLeaves: true);
            await Run(name, count, Variant.Plain, kicked: false, withoutCast: true);
        }
    }

    internal static async Task Play(string name, int seats, Variant variant)
    {
        foreach (var kicked in new[] { false, true })
            await Run(name, seats, variant, kicked);
    }

    private static async Task Run(string name, int seats, Variant variant, bool kicked,
        bool sourceLeaves = false, bool withoutCast = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library, atLeast: seats);
        var table = Table.Of(game);
        var caster = table.Owner;
        var controller = variant == Variant.Copy ? table.You : caster;
        var sweepsLand = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!
            .Contains("destroy all lands", StringComparison.Ordinal);
        var boards = game.Players.Select(player => new Board(player,
            game.Place(player, sweepsLand ? "Forest" : "Grizzly Bears"),
            game.Place(player, sweepsLand ? "Grizzly Bears" : "Forest"))).ToArray();

        var source = (Permanent)game.Place(caster, name, ZoneType.Hand);
        if (withoutCast)
        {
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, caster);
        }
        else
        {
            await KickedConditionGame.Cast(game, caster, source, kicked);
            using (game.Game.EnterScope())
            {
                var spell = Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top);
                if (variant == Variant.Copy) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, controller);
                await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => game.Script(player), game.Context());
                if (variant == Variant.Copy)
                {
                    Fx.Counter(game.Services.Stack, spell);
                    source = Assert.Single(controller.Zones.Battlefield.CardsView.OfType<Permanent>(),
                        card => card.IsToken && card.Name == name);
                }
            }
        }
        Assert.Equal(kicked, source.WasKicked);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        if (sourceLeaves) ScenarioKit.Leave(game, source, ZoneType.Exile);
        if (variant == Variant.ControlChange) game.Services.Effects.Register(ControlEffects.Gain(source, table.You));
        await game.ResolveAsync();

        foreach (var board in boards)
        {
            Assert.Equal(kicked || board.Seat == controller ? ZoneType.Graveyard : ZoneType.Battlefield, board.Affected.Zone);
            Assert.Equal(ZoneType.Battlefield, board.Unaffected.Zone);
        }
        Assert.Equal(sourceLeaves ? ZoneType.Exile : ZoneType.Battlefield, source.Zone);
    }

    private sealed record Board(Player Seat, Card Affected, Card Unaffected);
}
