using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using StackSpell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class JoinedSourcePowerSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;Whenever you cast an instant or sorcery spell^ put a +1/+1 counter on ~. Then ~ deals damage equal to its power to target opponent.)";
    private const string Slot = "ability[0].Effect.Steps[1].Amount";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Case("counter replacement", SourcePowerInteraction.Double, 2, 5, "Vorinclex, Monstrous Raider"),
        Case("Power", SourcePowerInteraction.Pump, 1, 6, "Rush of Adrenaline"),
        Case("zone identity", SourcePowerInteraction.Blink, 0, 5, "Rush of Adrenaline", "Flicker of Fate"),
        Case("damage prevention", SourcePowerInteraction.Prevent, 1, 0, "Deflecting Palm"),
    ];

    private static SecondEffectGame Case(string property, SourcePowerInteraction interaction, int counters, int damage,
        params string[] helpers) =>
        new(new("triggered", "source/power damage", property, ReadTime.Resolve), JoinedSourcePowerGames.Pyremaw, Citation,
            Slot, new QuantityDef.SourcePower("its"), typeof(JoinedSourcePowerGames),
            nameof(JoinedSourcePowerGames.TheWholeCardDealsItsPowerBesideASecondEffect),
            [JoinedSourcePowerGames.Pyremaw, 2, interaction, counters, damage], ["Shock", .. helpers]);
}

public enum SourcePowerInteraction { Double, Pump, Blink, Prevent, Prohibit, Remove }

public sealed class JoinedSourcePowerGames
{
    internal const string Pyremaw = "Caldera Pyremaw";
    internal const string Captain = "Captain Ripley Vance";

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory, SecondEffectCase]
    [InlineData(Pyremaw, 2, SourcePowerInteraction.Double, 2, 5)]
    [InlineData(Pyremaw, 4, SourcePowerInteraction.Double, 2, 5)]
    [InlineData(Captain, 2, SourcePowerInteraction.Double, 2, 5)]
    [InlineData(Captain, 4, SourcePowerInteraction.Double, 2, 5)]
    [InlineData(Pyremaw, 2, SourcePowerInteraction.Pump, 1, 6)]
    [InlineData(Pyremaw, 4, SourcePowerInteraction.Pump, 1, 6)]
    [InlineData(Captain, 2, SourcePowerInteraction.Pump, 1, 6)]
    [InlineData(Captain, 4, SourcePowerInteraction.Pump, 1, 6)]
    [InlineData(Pyremaw, 2, SourcePowerInteraction.Blink, 0, 5)]
    [InlineData(Pyremaw, 4, SourcePowerInteraction.Blink, 0, 5)]
    [InlineData(Captain, 2, SourcePowerInteraction.Blink, 0, 5)]
    [InlineData(Captain, 4, SourcePowerInteraction.Blink, 0, 5)]
    [InlineData(Pyremaw, 2, SourcePowerInteraction.Prevent, 1, 0)]
    [InlineData(Pyremaw, 4, SourcePowerInteraction.Prevent, 1, 0)]
    [InlineData(Captain, 2, SourcePowerInteraction.Prevent, 1, 0)]
    [InlineData(Captain, 4, SourcePowerInteraction.Prevent, 1, 0)]
    [InlineData(Pyremaw, 2, SourcePowerInteraction.Prohibit, 0, 3)]
    [InlineData(Pyremaw, 4, SourcePowerInteraction.Prohibit, 0, 3)]
    [InlineData(Captain, 2, SourcePowerInteraction.Prohibit, 0, 3)]
    [InlineData(Captain, 4, SourcePowerInteraction.Prohibit, 0, 3)]
    [InlineData(Pyremaw, 2, SourcePowerInteraction.Remove, 0, 3)]
    [InlineData(Pyremaw, 4, SourcePowerInteraction.Remove, 0, 3)]
    [InlineData(Captain, 2, SourcePowerInteraction.Remove, 0, 3)]
    [InlineData(Captain, 4, SourcePowerInteraction.Remove, 0, 3)]
    public async Task TheWholeCardDealsItsPowerBesideASecondEffect(
        string name, int seats, SourcePowerInteraction effect, int counters, int damage)
    {
        string[] helpers = effect switch
        {
            SourcePowerInteraction.Double => ["Vorinclex, Monstrous Raider"],
            SourcePowerInteraction.Pump => ["Rush of Adrenaline"],
            SourcePowerInteraction.Blink => ["Rush of Adrenaline", "Flicker of Fate"],
            SourcePowerInteraction.Prevent => ["Deflecting Palm"],
            SourcePowerInteraction.Prohibit => ["Vorinclex, Monstrous Raider"],
            SourcePowerInteraction.Remove => ["Unsummon"],
            _ => throw new ArgumentOutOfRangeException(nameof(effect)),
        };
        string[] casts = name == Captain ? ["Shock", "Memnite", "Counterspell"] : ["Shock"];
        Assert.Empty(CardPlayability.RefusedIn([name, .. casts, .. helpers], Core.CardData.EmbeddedCardRepository.Shared, seats));
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
        game.SetTurn(game.Alice);
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, name, name == Captain ? "2R" : "3RR");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        if (name == Pyremaw) Assert.Contains("Flying", game.Services.Effects.Compute(source).Keywords.AsEnumerable());

        if (effect == SourcePowerInteraction.Double) game.Place(game.Alice, "Vorinclex, Monstrous Raider");
        if (effect == SourcePowerInteraction.Prohibit) game.Place(game.Bob, "Vorinclex, Monstrous Raider");
        if (name == Captain)
        {
            var lead = await ScenarioKit.Cast(game, game.Alice, "Memnite", "");
            var spell = Assert.IsType<StackSpell>(game.Services.Stack.Top);
            await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, lead.Zone);
            Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
        }
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Alice);
        await JoinedSourcePowerInAGameTests.StackTrigger(game, game.Alice, game.Bob);
        var sourceObject = source.Ref;

        if (effect is SourcePowerInteraction.Pump or SourcePowerInteraction.Blink)
        {
            if (effect == SourcePowerInteraction.Blink)
                await ScenarioKit.Cast(game, game.Bob, "Flicker of Fate", "1W", source);
            await ScenarioKit.Cast(game, game.Bob, "Rush of Adrenaline", "R", source);
        }
        if (effect == SourcePowerInteraction.Prevent)
        {
            game.Script(game.Bob).QueueFromPile(source);
            await ScenarioKit.Cast(game, game.Bob, "Deflecting Palm", "RW");
        }
        if (effect == SourcePowerInteraction.Remove)
            await ScenarioKit.Cast(game, game.Bob, "Unsummon", "U", source);
        await game.ResolveAsync();

        Assert.Equal(counters, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(20 - damage, game.Bob.LifeTotal);
        if (effect == SourcePowerInteraction.Prevent) Assert.Equal(14, game.Alice.LifeTotal);
        Assert.All(game.Players.Skip(2), player => Assert.Equal(20, player.LifeTotal));
        if (effect == SourcePowerInteraction.Blink)
        {
            Assert.Equal(ZoneType.Battlefield, source.Zone);
            Assert.NotEqual(sourceObject, source.Ref);
        }
        if (name == Captain && source.Zone == ZoneType.Battlefield && effect != SourcePowerInteraction.Blink)
        {
            await ScenarioKit.Cast(game, game.Alice, "Memnite", "");
            await game.ResolveAsync();
            Assert.Equal(counters, source.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(20 - damage, game.Bob.LifeTotal);
        }
    }
}
