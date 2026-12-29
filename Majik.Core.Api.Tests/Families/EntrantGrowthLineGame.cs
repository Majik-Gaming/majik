using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The trigger's own entrant, death, or evolve supplies the event while the existing instruction runs.</summary>
internal static class EntrantGrowthLineGame
{
    internal static bool Plays(TriggeredAbilityDef frame) =>
        frame.If is ConditionDef.EntrantComparedWithSource || frame.When is TriggerDef.SelfEvolves or TriggerDef.WatchedEntersOrDies;

    internal static Task PlayFrame(TestGame game, TriggeredAbilityDef printed, TriggeredAbilityDef? frame,
        bool doubled, bool sourceLeaves)
    {
        var you = game.Alice;
        var fixture = CardDefinition.Creature("Fixture Source", "", 3, 3);
        if (frame is not null) fixture.WithAbility(frame);
        var bearer = (Card)DefinitionBuild.Build(fixture.Build(), you);
        var source = (Permanent)(printed.When is TriggerDef.WatchedEntersOrDies
            ? game.Enter(you, bearer)
            : game.Place(you, bearer));
        return Play(game, you, source, printed, doubled, sourceLeaves);
    }

    internal static async Task Play(TestGame game, Player you, Permanent source, TriggeredAbilityDef printed,
        bool doubled = false, bool sourceLeaves = false)
    {
        var death = printed.When is TriggerDef.WatchedEntersOrDies;
        var evolves = printed.When is TriggerDef.SelfEvolves;
        var entrant = CardDefinition.Creature("Fixture Large Creature", "", 12, 12).Build();
        if (evolves && !source.Abilities.OfType<TriggeredAbility>().Any(a => a.KeywordName == "Evolve"))
        {
            var evolve = Evolve.Build(source, you);
            source.AddAbility(evolve);
            game.Services.Triggers.RegisterTriggeredAbility(evolve);
        }

        var friend = (Permanent)game.Place(you, "Grizzly Bears");
        var opponent = (Permanent)game.Place(game.Players.First(player => player != you), "Grizzly Bears");
        CountersService.Add(friend, CounterType.PlusOnePlusOne);
        var friendBefore = friend.Counters.Count(CounterType.PlusOnePlusOne);
        var life = you.LifeTotal;
        var countOnSource = printed.Effect switch
        {
            EffectDef.PutCounters { Who: Affected.ThisObject } counters => counters,
            EffectDef.Instructions { Steps: [EffectDef.PutCounters counters, ..] } => counters,
            _ => null,
        };
        var before = countOnSource is null ? 0 : source.Counters.Count(countOnSource.Counter);
        var clues = you.Zones.Battlefield.CardsView.Count(card => card is Permanent { IsToken: true }
            && CurrentCharacteristics.HasSubtype(card, CardSubtype.Clue));
        var copies = you.Zones.Battlefield.CardsView.Count(card => card.Name == source.Name && card is Permanent { IsToken: true });
        if (death)
        {
            var dies = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(entrant, you));
            game.Leave(dies, ZoneType.Graveyard);
        }
        else game.Enter(you, (Card)DefinitionBuild.Build(entrant, you));

        if (evolves)
        {
            game.Services.Triggers.PutPendingTriggersOnStack(you);
            await CounterAbilityGame.ResolveTop(game);
        }
        var sourceAfterEvent = source.Counters.Count(CounterType.PlusOnePlusOne);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        var multiplier = doubled ? 2 : 1;
        if (countOnSource is not null && !sourceLeaves)
            Assert.Equal(before + multiplier * countOnSource.Count, source.Counters.Count(countOnSource.Counter));
        if (printed.Effect is EffectDef.Instructions { Steps: [_, EffectDef.CreatePredefinedTokens { Investigate: true }] })
            Assert.Equal(clues + multiplier, you.Zones.Battlefield.CardsView.Count(card => card is Permanent { IsToken: true }
                && CurrentCharacteristics.HasSubtype(card, CardSubtype.Clue)));
        if (printed.Effect is EffectDef.CreateTokenCopies)
            Assert.Equal(copies + multiplier - (sourceLeaves && source.IsToken ? 1 : 0),
                you.Zones.Battlefield.CardsView.Count(card => card.Name == source.Name && card is Permanent { IsToken: true }));
        if (printed.Effect is EffectDef.PutCounters { Who: Affected.Each })
        {
            Assert.Equal(friendBefore + multiplier, friend.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(0, opponent.Counters.Count(CounterType.PlusOnePlusOne));
            if (!sourceLeaves) Assert.Equal(sourceAfterEvent, source.Counters.Count(CounterType.PlusOnePlusOne));
        }
        if (printed.Effect is EffectDef.GainLife { Amount: QuantityDef.Fixed amount })
            Assert.Equal(life + amount.Value, you.LifeTotal);
    }
}
