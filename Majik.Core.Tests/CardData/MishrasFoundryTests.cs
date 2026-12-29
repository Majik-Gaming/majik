using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class MishrasFoundryTests
{
    [Fact]
    public async Task TheFoundryAnimatesAndPumpsOnlyAnAttackingAssemblyWorker()
    {
        const string name = "Mishra's Foundry";
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]));
        var land = (Permanent)game.Place(game.Alice, name);
        var worker = (Permanent)game.Place(game.Alice, "Assembly-Worker");
        var idle = (Permanent)game.Place(game.Alice, "Assembly-Worker");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Assert.IsType<Land>(land);
        Assert.False(land.IsEffectivelyCreature());
        Assert.Single(land.Abilities.OfType<ManaAbility>());
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2");
        var animate = Assert.Single(land.Abilities.OfType<ActivatedAbility>(), ability =>
            ability.Definition is ActivatedAbilityDef { Targets.Count: 0 });

        Assert.True(await game.ActivateAsync(game.Alice, animate));
        await game.ResolveAsync();
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Artifact));
        Assert.True(CurrentCharacteristics.HasSubtype(land, CardSubtype.AssemblyWorker));
        Assert.Equal((2, 2), (land.GetEffectivePower(), land.GetEffectiveToughness()));

        LiveAttack.Declare(game.Alice, game.Bob, worker, bear);
        var pump = Assert.Single(land.Abilities.OfType<ActivatedAbility>(), ability =>
            ability.Definition is ActivatedAbilityDef { Targets.Count: 1 });
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, pump, worker));
        Assert.Equal([worker], game.Script(game.Alice).TargetRequestsSeen.Single().LegalCandidates);
        Assert.True(land.IsTapped);
        await game.ResolveAsync();
        Assert.Equal((4, 4), (worker.GetEffectivePower(), worker.GetEffectiveToughness()));
        Assert.Equal((2, 2), (idle.GetEffectivePower(), idle.GetEffectiveToughness()));

        LiveAttack.End(game.Alice);
        await game.RunTurnAsync(game.Alice);
        Assert.False(land.IsEffectivelyCreature());
        Assert.Equal((2, 2), (worker.GetEffectivePower(), worker.GetEffectiveToughness()));
    }
}
