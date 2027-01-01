using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>Each opponent is affected once, or both are offered and only the chosen seat is affected (CR 102.2, 115.1, 608.2c).</summary>
public sealed class ThreeSeatJoinedInstructionGames
{
    private const OpponentWordings Each = OpponentWordings.EachOpponent;
    private const OpponentWordings Target = OpponentWordings.TargetOpponent;

    [Theory]
    [ThreeSeatCase("Acolyte of Aclazotz", 1, Each, "", 1, 1, false, "Grizzly Bears")]
    [ThreeSeatCase("Blight Keeper", 2, Target, "7B", 4, 4, true)]
    [ThreeSeatCase("Dreg Recycler", 1, Each, "", 1, 1, false, "Grizzly Bears")]
    [ThreeSeatCase("Essence Depleter", 2, Target, "1C", 1, 1, true)]
    [ThreeSeatCase("Fire Nation Archers", 2, Each, "5", 2, 0, false)]
    [ThreeSeatCase("Ill-Gotten Inheritance", 2, Target, "5B", 4, 4, true)]
    [ThreeSeatCase("Intruding Soulrager", 2, Each, "", 2, 0, false, "Bottomless Pool // Locker Room")]
    [ThreeSeatCase("Lampad of Death's Vigil", 1, Each, "1", 1, 1, false, "Grizzly Bears")]
    [ThreeSeatCase("Lathril, Blade of the Elves", 3, Each, "", 10, 10, false, "Llanowar Elves", 10)]
    [ThreeSeatCase("Specter of the Fens", 2, Target, "5B", 2, 2, true)]
    [ThreeSeatCase("Vampire Neonate", 1, Each, "2", 1, 1, false)]
    [ThreeSeatCase("Vampire Opportunist", 1, Each, "6B", 2, 2, false)]
    [ThreeSeatCase("Vermin Gorger", 1, Each, "", 2, 2, false, "Grizzly Bears")]
    public async Task ActivationChangesOnlyThePrintedSeats(string name, string mana, int lost, int gained,
        bool targets, string? fuel = null, int copies = 1)
    {
        using var game = Table();
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        for (var i = 0; fuel is not null && i < copies; i++) game.Place(game.Alice, fuel);
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.Instructions });
        Assert.True(await game.ActivateAsync(game.Alice, ability, targets ? [game.Carol] : []));
        await game.ResolveAsync();

        CheckSeats(game, targets, lost, gained);
    }

    [Fact]
    [ThreeSeatProof("Eriette's Whisper", 1, Target)]
    public async Task WhisperDiscardsOnlyFromTheChosenOpponent()
    {
        using var game = Table();
        var yours = game.Place(game.Alice, "Grizzly Bears");
        var untargeted = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var first = game.Place(game.Carol, "Island", ZoneType.Hand);
        var second = game.Place(game.Carol, "Mountain", ZoneType.Hand);
        var spell = game.Place(game.Alice, "Eriette's Whisper", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "3B");

        Assert.True(await game.CastAsync(game.Alice, spell, game.Carol, yours));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, untargeted.Zone);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        var role = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), permanent => permanent.IsToken);
        Assert.Equal("Wicked", role.Name);
        Assert.Same(yours, role.AttachedTo);
    }

    [Theory]
    [ThreeSeatCase("Dakmor Ghoul", 1, Target, 2, 2)]
    [ThreeSeatCase("Hierophant's Chalice", 1, Target, 1, 1)]
    [ThreeSeatCase("Highway Robber", 1, Target, 2, 2)]
    [ThreeSeatCase("Skymarch Bloodletter", 2, Target, 1, 1)]
    [ThreeSeatCase("Sphinx of Enlightenment", 2, Target, 0, 0, 3, 1)]
    [ThreeSeatCase("Vampire Sovereign", 2, Target, 3, 3)]
    public async Task EntryChangesOnlyTheChosenOpponent(string name, int lost, int gained, int draws = 0, int theirDraws = 0)
    {
        using var game = Table();
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        CheckSeats(game, targets: true, lost, gained);
        Assert.Equal(draws, game.Alice.Zones.Hand.Count);
        Assert.Equal(0, game.Bob.Zones.Hand.Count);
        Assert.Equal(theirDraws, game.Carol.Zones.Hand.Count);
    }

    [Theory]
    [ThreeSeatCase("Al Bhed Salvagers", 1, Target, true)]
    [ThreeSeatCase("Criminal Enterprise", 2, Each, false)]
    public async Task DeathChangesOnlyThePrintedSeats(string name, bool targets)
    {
        using var game = Table();
        game.Place(game.Alice, name);
        var token = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(1, 1, [CardSubtype.Villain]),
            game.Alice, game.Services.Zones);
        if (targets) game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Leave(token, ZoneType.Graveyard);
        await game.ResolveAsync();

        CheckSeats(game, targets, lost: 1, gained: 1);
    }

    [Theory]
    [ThreeSeatCase("Cori Mountain Stalwart", 1, Each, false, 2)]
    [ThreeSeatCase("Iron-Fist Pulverizer", 2, Target, true, 0)]
    public async Task TheSecondSpellChangesOnlyThePrintedSeats(string name, bool targets, int gained)
    {
        using var game = Table();
        game.Place(game.Alice, name);
        if (targets) game.Script(game.Alice).QueueTargets([game.Carol]);
        for (var i = 0; i < 2; i++)
        {
            Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Ornithopter", ZoneType.Hand)));
            await game.ResolveAsync();
        }

        CheckSeats(game, targets, lost: 2, gained);
    }

    [Theory]
    [ThreeSeatCase("Queza, Augur of Agonies", 1, Target, "Opt", "U")]
    [ThreeSeatCase("Thief of Hope", 1, Target, "Kami of Ancient Law", "1W")]
    public async Task ADrawOrASpiritSpellChangesOnlyTheChosenOpponent(string name, string spell, string mana)
    {
        using var game = Table();
        game.Place(game.Alice, name);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, spell, ZoneType.Hand)));
        await game.ResolveAsync();

        CheckSeats(game, targets: true, lost: 1, gained: 1);
    }

    [Fact]
    [ThreeSeatProof("Ill-Gotten Inheritance", 1, Each)]
    public async Task UpkeepHitsBothOpponentsAndGainsLifeOnce()
    {
        using var game = Table();
        game.Place(game.Alice, "Ill-Gotten Inheritance");
        await game.BeginStepAsync(StepStateType.Upkeep);

        CheckSeats(game, targets: false, lost: 1, gained: 1);
    }

    private static TestGame Table()
    {
        var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        foreach (var player in game.Players)
            for (var i = 0; i < 3; i++) game.Place(player, "Forest", ZoneType.Library);
        return game;
    }

    private static void CheckSeats(TestGame game, bool targets, int lost, int gained)
    {
        var requests = game.Script(game.Alice).TargetRequestsSeen;
        if (targets)
        {
            var request = Assert.Single(requests);
            Assert.True(request.LegalCandidates.ToHashSet().SetEquals([game.Bob, game.Carol]));
        }
        else Assert.Empty(requests);
        Assert.Equal(20 + gained, game.Alice.LifeTotal);
        Assert.Equal(targets ? 20 : 20 - lost, game.Bob.LifeTotal);
        Assert.Equal(20 - lost, game.Carol.LifeTotal);
    }
}
