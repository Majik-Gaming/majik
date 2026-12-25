using Majik.Bot.Heuristic;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

public sealed class KickedAmountBotTests
{
    // The exact request the caster got, including the offered targets. The 4/4 survives two but not four.
    [Theory]
    [InlineData(false, "Rumbling Baloth", false)]
    [InlineData(true, "Rumbling Baloth", true)]
    [InlineData(false, "Grizzly Bears", true)]
    public async Task TheBotAimsTheAnnouncedDamage(bool kicked, string name, bool lethal)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, name);
        var burst = game.Place(game.Alice, "Burst Lightning", ZoneType.Hand);
        game.AddMana(game.Alice, kicked ? "4R" : "R");
        game.Script(game.Alice).OtherTargets = request => TargetPolicy.Pick(game.Context(game.Alice), game.Alice, request);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(burst, [],
            AdditionalCosts: kicked ? [PrintedCastCosts.Kicker(burst)!] : [])));
        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(kicked ? 4 : 2, TargetEffect.OfSpell(burst, request, 0, 1).Damage);
        var life = game.Bob.LifeTotal;
        await game.ResolveAsync();
        Assert.Equal(lethal ? ZoneType.Graveyard : ZoneType.Battlefield, target.Zone);
        Assert.Equal(lethal ? life : life - 2, game.Bob.LifeTotal);
    }

    // CR 707.10c: the copy can aim at the 4/4 only the kicked branch can kill.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotRetargetsACopyUsingItsOwnDamage(bool kicked)
    {
        using var game = new TestGame();
        var baloth = game.Place(game.Alice, "Rumbling Baloth");
        var burst = game.Place(game.Alice, "Burst Lightning", ZoneType.Hand);
        game.AddMana(game.Alice, kicked ? "4R" : "R");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(burst, [],
            AdditionalCosts: kicked ? [PrintedCastCosts.Kicker(burst)!] : [])));
        var copy = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        game.Script(game.Bob).QueueTargets([game.Services.Stack.Top!]);
        game.Script(game.Bob).OtherTargets = request => TargetPolicy.Pick(game.Context(game.Bob), game.Bob, request);
        Assert.True(await game.CastAsync(game.Bob, copy));
        var life = game.Alice.LifeTotal;
        await game.ResolveAsync();
        Assert.Equal(kicked ? ZoneType.Graveyard : ZoneType.Battlefield, baloth.Zone);
        Assert.Equal(kicked ? life : life - 2, game.Alice.LifeTotal);
    }

    // CR 702.33g: a waiting spell only threatens the Spirit if the announced instruction removes it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOpposingGroupRemovalIsJudgedAsAnnounced(bool kicked)
    {
        using var game = new TestGame();
        var spirit = game.Place(game.Alice, "Blinking Spirit");
        var ability = Assert.Single(spirit.Abilities.OfType<ActivatedAbility>());
        var definition = CardDefinition.Instant("Group Fixture", "{U}").WithAbility(new KickerDef("{1}"))
            .Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(1)),
                kicked: new SpellDef(Seq<TargetSpec>.Empty, new EffectDef.Destroy(
                    new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature))))),
                wording: KickedWording.InsteadAfter).Build();
        var spell = game.Place(game.Bob, DefinitionBuild.Build(definition, game.Bob), ZoneType.Hand);
        game.AddMana(game.Bob, kicked ? "1U" : "U");
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(spell, [],
            AdditionalCosts: kicked ? [PrintedCastCosts.Kicker(spell)!] : [])));
        Assert.Equal(kicked, ReturnToHandActivationPolicy.WorthActivating(ability, game.Alice, game.Context(game.Alice)));
        await game.ResolveAsync();
        Assert.Equal(kicked ? ZoneType.Graveyard : ZoneType.Battlefield, spirit.Zone);
    }
}
