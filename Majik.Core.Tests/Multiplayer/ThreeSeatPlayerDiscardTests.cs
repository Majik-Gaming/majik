using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 101.4, 102.2, 508.5, 701.9. Play the printed instructions at a table with two opponents.
/// Targeted and defending-player instructions reach the third seat. Group instructions reach every named seat.</summary>
public sealed class ThreeSeatPlayerDiscardTests : IDisposable
{
    private const OpponentWordings Each = OpponentWordings.EachPlayer;
    private const OpponentWordings Foes = OpponentWordings.EachOpponent;
    private const OpponentWordings Target = OpponentWordings.TargetOpponent;

    private readonly TestGame _game = new(carol: new());
    private readonly List<DiscardedEvent> _discards;

    public ThreeSeatPlayerDiscardTests()
    {
        _discards = _game.Record<DiscardedEvent>();
        foreach (var seat in _game.Players)
            for (var i = 0; i < 4; i++)
                _game.Place(seat, "Island", ZoneType.Hand);
    }

    public void Dispose() => _game.Dispose();

    private void Discarded(int alice, int bob, int carol) =>
        Assert.Equal(new[] { alice, bob, carol }, _game.Players.Select(seat => _discards.Count(d => d.Player == seat)));

    private void OfferedBothOpponents()
    {
        var candidates = Assert.Single(_game.Script(_game.Alice).TargetRequestsSeen,
            request => request.LegalCandidates.Count > 0 && request.LegalCandidates.All(item => item is Player)).LegalCandidates;
        Assert.Equal(2, candidates.Count);
        Assert.Contains(_game.Bob, candidates);
        Assert.Contains(_game.Carol, candidates);
    }

    [Theory]
    [ThreeSeatCase("Brutal Nightstalker", 1, Target, 0, 0, true)]
    [ThreeSeatCase("Cackling Fiend", 1, Foes, 0, 1, false)]
    [ThreeSeatCase("Corrupt Court Official", 1, Target, 0, 0, true)]
    [ThreeSeatCase("Earsplitting Rats", 1, Each, 1, 1, false)]
    [ThreeSeatCase("Ebon Dragon", 2, Target, 0, 0, true)]
    [ThreeSeatCase("Elderfang Disciple", 1, Foes, 0, 1, false)]
    [ThreeSeatCase("Fugitive Listener", 1, Foes, 0, 1, false)]
    [ThreeSeatCase("Hecteyes", 1, Foes, 0, 1, false)]
    [ThreeSeatCase("Liliana's Specter", 2, Foes, 0, 1, false)]
    [ThreeSeatCase("Marsh Crocodile", 2, Each, 1, 1, false)]
    [ThreeSeatCase("Miasmic Mummy", 1, Each, 1, 1, false)]
    [ThreeSeatCase("Nezumi Informant", 1, Foes, 0, 1, false)]
    [ThreeSeatCase("Rank Rat", 1, Foes, 0, 1, false)]
    [ThreeSeatCase("Ravenous Rats", 1, Target, 0, 0, true)]
    [ThreeSeatCase("Ripclaw Wrangler", 1, Foes, 0, 1, false)]
    [ThreeSeatCase("Rotting Rats", 1, Each, 1, 1, false)]
    [ThreeSeatCase("Sibsig Icebreakers", 1, Each, 1, 1, false)]
    [ThreeSeatCase("Stony-Voiced Goblins", 1, Foes, 0, 1, false)]
    [ThreeSeatCase("Thoughtrender Lamia", 1, Foes, 0, 1, false)]
    [ThreeSeatCase("Virus Beetle", 1, Foes, 0, 1, false)]
    public async Task EnteringDiscardsFromTheNamedSeats(string name, int alice, int bob, bool targeted)
    {
        if (targeted)
        {
            _game.Script(_game.Alice).QueueTargets([_game.Carol]);
            _game.Script(_game.Alice).QueueYesNo(true);
        }
        await _game.EnterAsync(_game.Alice, name);
        await _game.ResolveAsync();
        if (targeted) OfferedBothOpponents();
        Discarded(alice, bob, 1);
    }

    [Fact]
    public async Task UnearthingRottingRatsDiscardsFromEachSeatAgain()
    {
        var rats = (Creature)_game.Place(_game.Alice, "Rotting Rats", ZoneType.Hand);
        _game.AddMana(_game.Alice, "1B");
        Assert.True(await _game.CastAsync(_game.Alice, rats));
        await _game.ResolveAsync();
        Discarded(1, 1, 1);

        _game.Leave(rats, ZoneType.Graveyard);
        _game.AddMana(_game.Alice, "1B");
        // CR 702.84a: unearth returns the Rats and triggers their entry ability again.
        var unearth = Assert.Single(rats.Abilities.OfType<ActivatedAbility>(), ability => ability.KeywordName == Unearth.Keyword);
        Assert.True(await _game.ActivateAsync(_game.Alice, unearth));
        await _game.ResolveAsync();
        Assert.True(rats.IsPresentOnBattlefield);
        Assert.True(CombatAbilities.HasHaste(rats));
        Discarded(2, 2, 2);

        await _game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Exile, rats.Zone);
    }

    [Theory]
    [ThreeSeatCase("Black Cat", 1, Target, 0, 0, 1)]
    [ThreeSeatCase("Deadbridge Shaman", 1, Target, 0, 0, 1)]
    [ThreeSeatCase("Elvish Doomsayer", 1, Foes, 0, 1, 1)]
    [ThreeSeatCase("Mindslicer", 1, Each, 4, 4, 4)]
    [ThreeSeatCase("Noxious Toad", 1, Foes, 0, 1, 1)]
    [ThreeSeatCase("Screeching Buzzard", 2, Foes, 0, 1, 1)]
    [ThreeSeatCase("Serum Raker", 2, Each, 1, 1, 1)]
    public async Task DyingDiscardsFromTheNamedSeats(string name, int alice, int bob, int carol)
    {
        var source = _game.Place(_game.Alice, name);
        if (bob == 0) _game.Script(_game.Alice).QueueTargets([_game.Carol]);
        _game.Leave(source, ZoneType.Graveyard);
        await _game.ResolveAsync();
        if (bob == 0) OfferedBothOpponents();
        Discarded(alice, bob, carol);
    }

    [Theory]
    [ThreeSeatCase("Deception", 1, Target, "2B", 0, 0, 2)]
    [ThreeSeatCase("Delirium Skeins", 1, Each, "2B", 3, 3, 3)]
    [ThreeSeatCase("Liliana's Spoils", 1, Target, "3B", 0, 0, 1)]
    [ThreeSeatCase("Mind Knives", 1, Target, "1B", 0, 0, 1)]
    [ThreeSeatCase("Tasigur's Cruelty", 2, Foes, "5B", 0, 2, 2)]
    [ThreeSeatCase("Unnerve", 1, Foes, "3B", 0, 2, 2)]
    public async Task ASpellDiscardsFromTheNamedSeats(string name, string mana, int alice, int bob, int carol)
    {
        var spell = _game.Place(_game.Alice, name, ZoneType.Hand);
        _game.AddMana(_game.Alice, mana);
        Assert.True(await _game.CastAsync(_game.Alice, spell, bob == 0 ? [_game.Carol] : []));
        await _game.ResolveAsync();
        if (bob == 0) OfferedBothOpponents();
        Discarded(alice, bob, carol);
    }

    [Fact, ThreeSeatProof("Herald of Anguish", 3, Foes)]
    public async Task TheHeraldsEndStepDiscardsFromBothOpponents()
    {
        _game.Place(_game.Alice, "Herald of Anguish");
        _game.SetTurn(_game.Alice);
        await _game.BeginStepAsync(StepStateType.End);
        Discarded(0, 1, 1);
    }

    [Theory]
    [ThreeSeatCase("Caligo Skin-Witch", 2, Foes, "4BB", 2)]
    [ThreeSeatCase("Phyrexian Espionage", 2, Foes, "3UB", 1)]
    public async Task ASpellKickedDiscardsFromBothOpponents(string name, string mana, int count)
    {
        var spell = _game.Place(_game.Alice, name, ZoneType.Hand);
        for (var i = 0; i < 2; i++) _game.Place(_game.Alice, "Forest", ZoneType.Library);
        _game.AddMana(_game.Alice, mana);
        Assert.True(await _game.ActAsync(_game.Alice, new PriorityAction.CastSpell(spell, [],
            AdditionalCosts: [PrintedCastCosts.Kicker(spell)!])));
        await _game.ResolveAsync();
        Discarded(0, count, count);
    }

    [Fact, ThreeSeatProof("Mindlash Sliver", 1, Each)]
    [Trait("ReleaseCohort", "check")]
    public async Task MindlashSliverLetsAnotherSliverMakeEverySeatDiscard()
    {
        var giver = (Permanent)_game.Place(_game.Alice, "Mindlash Sliver");
        var sliver = (Permanent)_game.Place(_game.Bob, "Metallic Sliver");
        _game.AddMana(_game.Bob, "1");

        Assert.True(await _game.ActivateAsync(_game.Bob, Assert.Single(sliver.Abilities.OfType<ActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, sliver.Zone);
        Assert.True(giver.IsPresentOnBattlefield);
        await _game.ResolveAsync();

        Discarded(1, 1, 1);
    }

    [Theory]
    [ThreeSeatCase("Liliana's Steward", 1, Target, "", false)]
    [ThreeSeatCase("Rix Maadi, Dungeon Palace", 2, Each, "1BR", true)]
    [ThreeSeatCase("Urborg Mindsucker", 1, Target, "B", false)]
    public async Task AnActivationDiscardsFromTheNamedSeats(string name, string mana, bool everyone)
    {
        var source = (Permanent)_game.Place(_game.Alice, name);
        source.ClearSummoningSickness();
        if (mana.Length > 0) _game.AddMana(_game.Alice, mana);
        var ability = source.Abilities.OfType<IActivatedAbility>().Last();
        Assert.True(await _game.ActivateAsync(_game.Alice, ability, everyone ? [] : [_game.Carol]));
        await _game.ResolveAsync();
        if (!everyone) OfferedBothOpponents();
        Discarded(everyone ? 1 : 0, everyone ? 1 : 0, 1);
    }

    [Theory]
    [ThreeSeatCase("Bottomless Pit", 1, Each, false)]
    [ThreeSeatCase("Cunning Lethemancer", 1, Each, true)]
    [ThreeSeatCase("Necrogen Mists", 1, Each, false)]
    public async Task UpkeepDiscardsFromTheNamedSeats(string name, bool everyoneOnOurTurn)
    {
        _game.Place(_game.Alice, name);
        _game.SetTurn(_game.Carol);
        await _game.BeginStepAsync(StepStateType.Upkeep);
        Discarded(0, 0, everyoneOnOurTurn ? 0 : 1);
        if (!everyoneOnOurTurn) return;
        _game.SetTurn(_game.Alice);
        await _game.BeginStepAsync(StepStateType.Upkeep);
        Discarded(1, 1, 1);
    }

    [Fact, ThreeSeatProof("Burning Inquiry", 1, Each)]
    public async Task EverybodyDrawsBeforeTheRandomDiscards()
    {
        foreach (var seat in _game.Players)
            for (var i = 0; i < 3; i++) _game.Place(seat, "Forest", ZoneType.Library);
        var draws = _game.Record<CardDrawnEvent>();
        var spell = _game.Place(_game.Alice, "Burning Inquiry", ZoneType.Hand);
        _game.AddMana(_game.Alice, "R");
        Assert.True(await _game.CastAsync(_game.Alice, spell));
        var drawnBeforeDiscard = new List<int>();
        _game.Services.EventBus.Subscribe<DiscardedEvent>(_ => drawnBeforeDiscard.Add(draws.Count));
        await _game.ResolveAsync();
        Discarded(3, 3, 3);
        Assert.All(_game.Players, seat => Assert.Equal(3, draws.Count(item => item.Player == seat)));
        Assert.All(drawnBeforeDiscard, total => Assert.Equal(9, total));
        Assert.Single(_discards.Select(item => item.Together).Distinct());
    }

    [Fact, ThreeSeatProof("Ashiok's Adept", 1, Foes)]
    public async Task TargetingTheAdeptWithASpellDiscardsFromBothOpponents()
    {
        var adept = _game.Place(_game.Alice, "Ashiok's Adept");
        var spell = _game.Place(_game.Alice, "Shock", ZoneType.Hand);
        _game.AddMana(_game.Alice, "R");
        Assert.True(await _game.CastAsync(_game.Alice, spell, adept));
        await _game.ResolveAsync();
        Discarded(0, 1, 1);
    }

    [Fact, ThreeSeatProof("Aspect of Lamprey", 2, Target)]
    public async Task TheAuraDiscardsFromTheChosenOpponentAsItEnters()
    {
        var host = _game.Place(_game.Alice, "Grizzly Bears");
        var aura = _game.Place(_game.Alice, "Aspect of Lamprey", ZoneType.Hand);
        _game.AddMana(_game.Alice, "3B");
        Assert.True(await _game.CastAsync(_game.Alice, aura, host));
        _game.Script(_game.Alice).QueueTargets([_game.Carol]);
        await _game.ResolveAsync();
        OfferedBothOpponents();
        Discarded(0, 0, 2);
    }

    [Fact, ThreeSeatProof("Cult Guildmage", 2, Target)]
    public async Task TheGuildmageCanAimItsDamageAtEitherOpponent()
    {
        var guildmage = (Permanent)_game.Place(_game.Alice, "Cult Guildmage");
        guildmage.ClearSummoningSickness();
        _game.AddMana(_game.Alice, "R");
        Assert.True(await _game.ActivateAsync(_game.Alice, guildmage.Abilities.OfType<IActivatedAbility>().Last(), _game.Carol));
        await _game.ResolveAsync();
        OfferedBothOpponents();
        Assert.Equal(20, _game.Bob.LifeTotal);
        Assert.Equal(19, _game.Carol.LifeTotal);
    }

    [Fact, ThreeSeatProof("Shrieking Specter", 2, OpponentWordings.DefendingPlayer)]
    public async Task OnlyTheAttackedOpponentDiscards()
    {
        await HitCarol("Shrieking Specter");
        Discarded(0, 0, 1);
    }

    [Fact, ThreeSeatProof("Neheb, the Worthy", 4, Each)]
    [Trait("ReleaseCohort", "check")]
    public async Task NehebsCombatHitMakesAllThreeSeatsDiscard()
    {
        await HitCarol("Neheb, the Worthy");
        Discarded(1, 1, 1);
    }

    private async Task HitCarol(string name)
    {
        var attacker = (Permanent)_game.Place(_game.Alice, name);
        attacker.ClearSummoningSickness();
        _game.Place(_game.Alice, "Island", ZoneType.Library);
        _game.Script(_game.Alice).QueueAttackers(new CombatPlan([new(attacker, _game.Carol)]));
        await _game.RunTurnAsync(_game.Alice);
    }
}
