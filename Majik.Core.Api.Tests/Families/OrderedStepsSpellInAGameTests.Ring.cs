using Majik.Core.CardData;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    // The oracles below read the battlefield and library at the moment temptation finishes (CR 608.2c, 701.54).
    private static async Task TemptAsTheLastStep(string name, int seats)
    {
        using var game = Table.New(deck: [], atLeast: seats);
        var you = game.Alice;
        var foe = game.Bob;
        game.SetTurn(you);
        var bearer = (Permanent)game.Place(you, "Grizzly Bears");
        var creature = (Permanent)game.Place(foe, "Runeclaw Bear");
        var others = game.Players.Skip(1).Select(player => game.Place(player, new Creature("Other creature", "", 2, 2))).ToArray();
        var top = game.Place(you, "Plains", ZoneType.Library);
        var second = game.Place(you, "Island", ZoneType.Library);
        var grave = game.Place(you, "Aven Squire", ZoneType.Graveyard);
        var battlefieldObject = bearer.Ref;
        var lifeBefore = foe.LifeTotal;
        object[] targets = name switch
        {
            "Birthday Escape" or "The Black Breath" => [],
            "Bombadil's Song" or "Dreadful as the Storm" or "Slip On the Ring" => [bearer],
            "Ranger's Firebrand" => [foe],
            "Sam's Desperate Rescue" => [grave],
            _ => [creature],
        };
        if (name == "Slip On the Ring") bearer.ChangeController(foe);
        if (name == "Horses of the Bruinen") game.Script(you).QueueScryDecision(new([top], []));

        var wasApplied = false;
        var completed = game.Record<RingTemptedEvent>();
        game.Services.EventBus.Subscribe<RingTemptedEvent>(item =>
        {
            if (item.Player != you) return;
            wasApplied = name switch
            {
                "Birthday Escape" => top.Zone == ZoneType.Hand,
                "Bombadil's Song" => bearer.GetEffectivePower() == 3 && StaticBonusProof.Keywords(bearer).Contains("hexproof"),
                "Claim the Precious" => creature.Zone == ZoneType.Graveyard,
                "Dreadful as the Storm" => bearer.GetEffectivePower() == 5 && bearer.GetEffectiveToughness() == 5,
                "Horses of the Bruinen" => creature.Zone == ZoneType.Hand && you.Zones.Library.GetCards().First() == second,
                "Ranger's Firebrand" => foe.LifeTotal == lifeBefore - 2,
                "Sam's Desperate Rescue" => grave.Zone == ZoneType.Hand,
                "Slip On the Ring" => bearer.Zone == ZoneType.Battlefield && bearer.Controller == you && bearer.Ref != battlefieldObject,
                "Soothing of Sméagol" => creature.Zone == ZoneType.Hand,
                "The Black Breath" => bearer.GetEffectivePower() == 2
                    && others.All(enemy => enemy.GetEffectivePower() == 1 && enemy.GetEffectiveToughness() == 1),
                _ => false,
            };
        });

        var mana = SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost);
        if (name == "Horses of the Bruinen")
        {
            game.AddMana(you, mana);
            var spell = game.Place(you, name, ZoneType.Hand);
            game.Script(you).QueueTargets([creature, others[0]]);
            Assert.True(await game.CastAsync(you, spell));
        }
        else await ScenarioKit.Cast(game, you, name, mana, targets);
        await game.ResolveAsync();

        Assert.True(wasApplied, $"{name} does its first instruction before tempting its controller");
        Assert.Same(bearer, Assert.Single(completed).Chosen);
    }
}
