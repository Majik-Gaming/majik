using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("Checks the kicker receipt after a spell copy, control change, and a permanent leaving and reentering.")]
public sealed class KickedEntryRewardInAGameTests
{
    internal static bool Reads(TriggeredAbilityDef? frame) =>
        frame is { When: TriggerDef.EntersSelf, If: ConditionDef.SourceWasKicked,
            Effect: EffectDef.CreateTokenCopies { Of: CopiedObject.ThisObject, EntersTapped: true }
                or EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed { Value: 8 }, Abilities.Count: 0, Fate: null }
                or EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed { Value: 1 }, Subtypes: [CardSubtype.Drake],
                    Keywords: ["Flying"], Abilities.Count: 0, Fate: null } };

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Josu Vess, Lich Knight")]
    [InlineData("Skyclave Relic")]
    [InlineData("Roost of Drakes")]
    public async Task OnlyTheEntryFromTheKickedSpellMakesTokens(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            await Play(name, Variant.Plain, seats, blink: true);
            await Play(name, Variant.Copy, seats);
            await Play(name, Variant.ControlChange, seats);
        }
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    [InlineData(false, 6)]
    [InlineData(true, 6)]
    public async Task BothBotsPayForRelicCopiesWhenAffordable(bool shipped, int lands)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 18)]);
        using var game = new TestGame(seat, seat, seat, seed: 71, dave: seat);
        var you = game.Alice;
        foreach (var player in game.Players)
            game.SetAgent(player, shipped ? BotSeat.Create(player, "Default", 71, "heuristic") : new HeuristicBotAgent());
        var relic = (Permanent)game.Place(you, "Skyclave Relic", ZoneType.Hand);
        for (var i = 0; i < lands; i++) game.Place(you, "Forest");
        game.SetTurn(you, turn: 2);
        var casts = game.Record<SpellCastEvent>();
        var paid = lands == 6;

        await game.PlayOnAsync(you, turn: 2, lastTurn: 2).WaitAsync(HangGuard.Bound);

        var cast = Assert.Single(casts, item => item.Spell.Card == relic);
        Assert.Equal(paid, Assert.IsType<Majik.Core.Spells.Spell>(cast.Spell).WasKicked);
        Assert.Equal(paid ? 2 : 0, you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(piece => piece.IsToken && piece.Name == relic.Name));
    }

    internal static async Task Play(string name, Variant variant, int seats, bool blink = false)
    {
        foreach (var paid in new[] { false, true })
        {
            using var game = Table.New(variant, ScenarioKit.Library, atLeast: seats);
            var table = Table.Of(game);
            var caster = table.Owner;
            var controller = variant == Variant.Copy ? table.You : caster;
            var card = (Permanent)game.Place(caster, name, ZoneType.Hand);
            await KickedConditionGame.Cast(game, caster, card, paid);
            using (game.Game.EnterScope())
            {
                var spell = Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top);
                if (variant == Variant.Copy) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, controller);
                await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => game.Script(player), game.Context());
                if (variant == Variant.Copy)
                {
                    Fx.Counter(game.Services.Stack, spell);
                    card = Assert.Single(controller.Zones.Battlefield.CardsView.OfType<Permanent>());
                    Assert.True(card.IsToken);
                }
            }

            Assert.Equal(paid, card.WasKicked);
            Assert.Equal(paid ? 1 : 0, game.Services.Triggers.PendingCount);
            if (variant == Variant.ControlChange) game.Services.Effects.Register(ControlEffects.Gain(card, table.You));
            await game.ResolveAsync();
            Check(game, controller, card, name == "Skyclave Relic", paid);
            if (!blink || !paid) continue;
            ScenarioKit.Leave(game, card, ZoneType.Exile);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, caster);
            Assert.False(card.WasKicked);
            Assert.Equal(0, game.Services.Triggers.PendingCount);
            await game.ResolveAsync();
            Check(game, controller, card, name == "Skyclave Relic", paid);
        }
    }

    internal static async Task PlayReading(TestGame game, string name, TriggeredAbilityDef? ability,
        bool sourceLeaves = false, bool doubled = false)
    {
        var caster = game.Alice;
        var relic = name == "Skyclave Relic";
        var definition = relic ? CardDefinition.Artifact(name, "{2}")
            : name == "Roost of Drakes" ? CardDefinition.Enchantment(name, "{2}")
            : CardDefinition.Creature(name, "{2}", 4, 5);
        definition.WithAbility(new KickerDef("{1}"));
        if (relic) definition.WithAbility(new AbilityDef.Keyword("Indestructible"));
        if (ability is not null) definition.WithAbility(ability);
        var card = (Permanent)game.Place(caster, DefinitionBuild.Build(definition.Build(), caster), ZoneType.Hand);
        await KickedConditionGame.Enter(game, caster, card);
        if (sourceLeaves) ScenarioKit.Leave(game, card, ZoneType.Exile);
        await game.ResolveAsync();
        Check(game, caster, card, relic, paid: true, doubled);
    }

    private static void Check(TestGame game, Players.Player controller, Permanent entrant, bool relic, bool paid,
        bool doubled = false)
    {
        var pieces = controller.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card != entrant).ToArray();
        var drakes = entrant.Name == "Roost of Drakes";
        Assert.Equal(paid ? (relic ? 2 : drakes ? 1 : 8) * (doubled ? 2 : 1) : 0, pieces.Length);
        Assert.All(game.Players.Where(player => player != controller),
            opponent => Assert.DoesNotContain(opponent.Zones.Battlefield.CardsView, card => card is Permanent { IsToken: true } && card != entrant));
        Assert.All(pieces, piece =>
        {
            Assert.True(piece.IsToken);
            Assert.False(piece.WasKicked); // CR 707.2, 707.10
            if (relic)
            {
                Assert.Equal(entrant.Name, piece.Name);
                Assert.True(piece.HasEffectiveKeyword("Indestructible"));
                Assert.True(piece.IsTapped);
            }
            else if (drakes) KickedCastRewardInAGameTests.CheckDrake(piece);
            else
            {
                Assert.Equal((2, 2), (piece.GetEffectivePower(), piece.GetEffectiveToughness()));
                Assert.True(piece.HasEffectiveKeyword("Menace"));
                Assert.True(CurrentCharacteristics.HasSubtype(piece, CardSubtype.Zombie));
                Assert.True(CurrentCharacteristics.HasSubtype(piece, CardSubtype.Knight));
                Assert.Equal(ManaColor.Black, Assert.Single(piece.GetEffectiveColors()));
            }
        });
    }
}
