using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using StackSpell = Majik.Core.Spells.Spell;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays fixed discards and their riders in printed order (CR 608.2c, 701.9a).</summary>
internal static class OrderedDiscardSpellGame
{
    internal static async Task Play(string name, JoinedInstructionObservation printed, int seats, SpellDef? fixture = null)
    {
        using var game = Table.New(deck: [.. Enumerable.Repeat("Plains", 20)], atLeast: seats);
        var you = game.Alice;
        var target = printed.TargetsPlayer ? game.Players[^1] : null;
        game.SetTurn(you);
        DiscardInstructionGame.FillHands(game);

        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        ICard card;
        if (fixture is not null)
        {
            var definition = CardDefinition.Sorcery("Discard instruction fixture", "{0}").WithSpell(fixture).Build();
            card = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
            if (target is not null) game.Script(you).QueueTargets([target]);
            Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [])), name);
        }
        else if (string.IsNullOrEmpty(row.ManaCost))
        {
            var suspended = Assert.IsAssignableFrom<Card>(game.Place(you, name, ZoneType.Exile));
            card = suspended;
            ExilePlayPermission.Grant(suspended, you, PermittedCastPrice.WithoutPayingItsManaCost);
            var way = Assert.Single(PlayPermissions.Casts(you, game.Players, you, 1), cast => cast.Card == card);
            Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Cost)));
        }
        else card = await ScenarioKit.Cast(game, you, name, SpellLines.Mana(row.ManaCost), target is null ? [] : [target]);
        var spell = Assert.IsType<StackSpell>(game.Services.Stack.GetAll().Single());
        Assert.Equal(target is null ? 0 : 1, spell.ChosenTargets.Count);
        var check = printed.Watch(game, you, card, target);
        await game.ResolveAsync();
        check();
    }
}
