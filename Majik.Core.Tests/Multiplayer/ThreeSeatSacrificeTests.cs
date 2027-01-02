using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// "Sacrifices ... of their choice" at a table of three (CR 101.4, 102.2, 102.3, 701.21a): "each player" takes
/// from all three, "each opponent" from Bob and Carol, "target opponent" from the one Alice names and not the
/// other, and "that player" from the player whose upkeep or source it is. Each case gives every seat the same
/// things to give up and counts what each seat sacrificed.
/// </summary>
public sealed class ThreeSeatSacrificeTests : IDisposable
{
    private const OpponentWordings Each = OpponentWordings.EachOpponent;
    private const OpponentWordings Target = OpponentWordings.TargetOpponent;
    private const OpponentWordings Players = OpponentWordings.EachPlayer;
    private const OpponentWordings An = OpponentWordings.AnOpponent;
    private const OpponentWordings Defending = OpponentWordings.DefendingPlayer;

    private const string Bear = "Grizzly Bears";

    private readonly TestGame _game = new(carol: new());

    public void Dispose() => _game.Dispose();

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;
    private Player[] Seats => [Alice, Bob, Carol];

    /// <param name="how">How the line is set off; after a colon, the mana paid.</param>
    /// <param name="fodder">What each seat has to give up, one name or several joined with "|".</param>
    /// <param name="have">How many of each every seat has.</param>
    /// <param name="lost">What Alice, Bob and Carol sacrifice, in that order.</param>
    [Theory]
    [ThreeSeatCase("Abyssal Gatekeeper", 1, Players, "die", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Abyssal Gorestalker", 1, Players, "enter", Bear, 3, "2,2,2")]
    [ThreeSeatCase("Accursed Marauder", 1, Players, "enter", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Agent of the Fates", 2, Each, "heroic:G", Bear, 2, "0,1,1")]
    [ThreeSeatCase("Akki Blizzard-Herder", 1, Players, "die", "Forest", 2, "1,1,1")]
    [ThreeSeatCase("Anowon, the Ruin Sage", 1, Players, "upkeep-mine", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Barter in Blood", 1, Players, "cast:2BB", Bear, 3, "2,2,2")]
    [ThreeSeatCase("Benalish Sleeper", 2, Players, "kicked:1BW", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Blighted Fen", 2, Target, "activate:4B", Bear, 2, "1,0,1")]
    [ThreeSeatCase("Braids, Cabal Minion", 1, Players, "upkeeps", "Mind Stone", 2, "1,1,1")]
    [ThreeSeatCase("Butcher of Malakir", 2, Each, "death", Bear, 2, "0,1,1")]
    [ThreeSeatCase("Chain Devil", 1, Players, "enter", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Clip Wings", 1, Each, "cast:1G", "Storm Crow", 2, "0,1,1")]
    [ThreeSeatCase("Cornered by Black Mages", 1, Target, "cast:1BB", Bear, 2, "0,0,1")]
    [ThreeSeatCase("Crack the Earth", 1, Players, "cast:R", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Crude Bent Blade", 1, Target, "enter", Bear, 2, "0,0,1")]
    [ThreeSeatCase("Cruel Edict", 1, Target, "cast:1B", Bear, 2, "0,0,1")]
    [ThreeSeatCase("Defiler of Souls", 2, Players, "upkeeps", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Demon's Disciple", 1, Players, "enter", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Destructive Flow", 1, Players, "upkeeps", "Boros Guildgate", 2, "1,1,1")]
    [ThreeSeatCase("Destructive Force", 1, Players, "cast:5RR", "Forest", 6, "5,5,5")]
    [ThreeSeatCase("Dictate of Erebos", 2, Each, "death", Bear, 2, "0,1,1")]
    [ThreeSeatCase("Fleshbag Marauder", 1, Players, "enter", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Gaius van Baelsar", 1, Players, "mode", "token", 2, "1,1,1", 0, ModeArgument = 4)]
    [ThreeSeatCase("Gaius van Baelsar", 1, Players, "mode", Bear, 2, "1,1,1", 1, ModeArgument = 4)]
    [ThreeSeatCase("Gaius van Baelsar", 1, Players, "mode", "Glorious Anthem", 2, "1,1,1", 2, ModeArgument = 4)]
    [ThreeSeatCase("Hurloon Shaman", 1, Players, "die", "Forest", 2, "1,1,1")]
    [ThreeSeatCase("Innocent Blood", 1, Players, "cast:B", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Lokhust Heavy Destroyer", 2, Players, "enter", Bear, 2, "1,1,1")]
    [ThreeSeatCase("M.O.D.O.K., Evil Intellect", 2, Target, "second-draw:2U", Bear, 2, "0,0,1")]
    [ThreeSeatCase("Merciless Executioner", 1, Players, "enter", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Michiko Konda, Truth Seeker", 1, An, "bolted", Bear, 2, "0,1,1")]
    [ThreeSeatCase("Molder Slug", 1, Players, "upkeeps", "Mind Stone", 2, "1,1,1")]
    [ThreeSeatCase("Nefarox, Overlord of Grixis", 3, Defending, "attack-alone", Bear, 2, "0,0,1")]
    [ThreeSeatCase("Perilous Predicament", 1, Each, "cast:4B", "Memnite|Grizzly Bears", 2, "0,2,2")]
    [ThreeSeatCase("Pharika's Libation", 1, Target, "mode-cast:2B", Bear, 2, "0,0,1", 0, ModeArgument = 4)]
    [ThreeSeatCase("Pharika's Libation", 1, Target, "mode-cast:2B", "Glorious Anthem", 2, "0,0,1", 1, ModeArgument = 4)]
    [ThreeSeatCase("Predatory Nightstalker", 1, Target, "may-enter", Bear, 2, "0,0,1")]
    [ThreeSeatCase("Razing Snidd", 2, Players, "enter", "Forest", 2, "1,1,1")]
    [ThreeSeatCase("Renounce the Guilds", 1, Players, "cast:1W", "Watchwolf", 2, "1,1,1")]
    [ThreeSeatCase("Run Afoul", 1, Target, "cast:G", "Storm Crow", 2, "0,0,1")]
    [ThreeSeatCase("Ruthless Deathfang", 2, Target, "own-sacrifice:B", Bear, 3, "1,1,2")]
    [ThreeSeatCase("Ruthless Winnower", 1, Players, "upkeeps", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Silverclad Ferocidons", 1, Each, "damaged", Bear, 2, "0,1,1")]
    [ThreeSeatCase("Simplify", 1, Players, "cast:G", "Glorious Anthem", 2, "1,1,1")]
    [ThreeSeatCase("Slum Reaper", 1, Players, "enter", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Stoneshaker Shaman", 1, Players, "end-steps", "Forest", 2, "1,1,1")]
    [ThreeSeatCase("Storm Fleet Arsonist", 1, Target, "raid", Bear, 2, "0,0,1")]
    [ThreeSeatCase("Tectonic Break", 1, Players, "cast-x:2RR", "Forest", 3, "2,2,2")]
    [ThreeSeatCase("Thresher Beast", 1, Defending, "blocked", "Forest", 2, "0,0,1")]
    [ThreeSeatCase("Tremble", 1, Players, "cast:1R", "Forest", 2, "1,1,1")]
    [ThreeSeatCase("Trial of Ambition", 1, Target, "enter", Bear, 2, "0,0,1")]
    [ThreeSeatCase("Undercity's Embrace", 1, Target, "cast:2B", Bear, 2, "0,0,1")]
    [ThreeSeatCase("Wasteland Raider", 2, Players, "enter", Bear, 2, "1,1,1")]
    [ThreeSeatCase("Wildfire", 1, Players, "cast:4RR", "Forest", 5, "4,4,4")]
    public async Task EveryPlayerNamed_SacrificesOfTheirChoice(
        string card, string how, string fodder, int have, string lost, int mode = 0)
    {
        foreach (var seat in Seats)
        {
            if (fodder == "token") Tokens(seat, have);
            else
                foreach (var name in fodder.Split('|'))
                    for (var i = 0; i < have; i++) _game.Place(seat, name);
            for (var i = 0; i < 6; i++) _game.Place(seat, "Island", ZoneType.Library);
        }
        var given = _game.Record<PermanentSacrificedEvent>();

        var (way, mana) = how.Split(':') is [var w, var m] ? (w, m) : (how, "");
        await SetOff(card, way, mana, mode);

        Seats.Select(seat => given.Count(e => e.SacrificingPlayer == seat)).Should()
            .Equal(lost.Split(',').Select(int.Parse), card);
    }

    // Carol is the opponent named, attacked or named second: the seat a "the other player" shortcut misses.
    private async Task SetOff(string card, string way, string mana, int mode)
    {
        var script = _game.Script(Alice);
        Card InHand()
        {
            var held = _game.Place(Alice, card, ZoneType.Hand);
            if (mana.Length > 0) _game.AddMana(Alice, mana);
            return held;
        }
        bool NamesAnOpponent() => card is "Cornered by Black Mages" or "Cruel Edict" or "Pharika's Libation"
            or "Run Afoul" or "Undercity's Embrace";

        switch (way)
        {
            case "cast":
                var spell = InHand();
                Assert.True(await _game.CastAsync(Alice, spell, NamesAnOpponent() ? [Carol] : []), card);
                break;
            case "cast-x":
                var scaled = InHand();
                script.QueueX(2);
                Assert.True(await _game.CastAsync(Alice, scaled), card);
                break;
            case "mode-cast":
                var chosen = InHand();
                script.QueueMode(mode);
                Assert.True(await _game.CastAsync(Alice, chosen, Carol), card);
                break;
            case "kicked":
                var kicked = InHand();
                Assert.True(await _game.ActAsync(Alice, new PriorityAction.CastSpell(
                    kicked, [], AdditionalCosts: [PrintedCastCosts.Kicker(kicked)!])), card);
                break;
            case "enter":
                script.QueueTargets([Carol]);
                _game.Enter(Alice, InHand());
                break;
            case "may-enter":
                script.QueueYesNo(true);
                script.QueueTargets([Carol]);
                _game.Enter(Alice, InHand());
                break;
            case "mode":
                script.QueueMode(mode);
                _game.Enter(Alice, InHand());
                break;
            case "die":
                Bury(_game.Place(Alice, card));
                break;
            case "death":
                _game.Place(Alice, card);
                Bury(Alice.Zones.Battlefield.CardsView.OfType<Card>().First(held => held.Name == Bear));
                break;
            case "upkeep-mine":
                _game.Place(Alice, card);
                await BeginAsync(Alice, StepStateType.Upkeep, 1);
                break;
            case "upkeeps":
                // Alice's comes last: what she gives up may be the card itself.
                _game.Place(Alice, card);
                foreach (var (player, turn) in new[] { (Bob, 2), (Carol, 3), (Alice, 4) })
                    await BeginAsync(player, StepStateType.Upkeep, turn);
                return;
            case "end-steps":
                _game.Place(Alice, card);
                for (var turn = 0; turn < 3; turn++) await BeginAsync(Seats[turn], StepStateType.End, turn + 1);
                return;
            case "activate":
                var source = _game.Place(Alice, card);
                _game.AddMana(Alice, mana);
                script.QueueTargets([Carol]);
                Assert.True(await _game.ActivateAsync(Alice,
                    source.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility)), card);
                break;
            case "heroic":
                var hero = _game.Place(Alice, card);
                var growth = _game.Place(Alice, "Giant Growth", ZoneType.Hand);
                _game.AddMana(Alice, mana);
                Assert.True(await _game.CastAsync(Alice, growth, hero), card);
                break;
            case "second-draw":
                _game.Place(Alice, card);
                _game.SetTurn(Alice);
                var divination = _game.Place(Alice, "Divination", ZoneType.Hand);
                _game.AddMana(Alice, mana);
                script.QueueTargets([Carol]);
                Assert.True(await _game.CastAsync(Alice, divination), card);
                break;
            case "own-sacrifice":
                _game.Place(Alice, card);
                var blood = _game.Place(Alice, "Innocent Blood", ZoneType.Hand);
                _game.AddMana(Alice, mana);
                script.QueueTargets([Carol]);
                Assert.True(await _game.CastAsync(Alice, blood), card);
                break;
            case "bolted":
                _game.Place(Alice, card);
                foreach (var caster in new[] { Bob, Carol })
                {
                    var bolt = _game.Place(caster, "Lightning Bolt", ZoneType.Hand);
                    _game.AddMana(caster, "R");
                    Assert.True(await _game.CastAsync(caster, bolt, Alice), card);
                    await _game.ResolveAsync();
                }
                return;
            case "damaged":
                var hurt = _game.Place(Alice, card);
                var shock = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
                _game.AddMana(Alice, "R");
                Assert.True(await _game.CastAsync(Alice, shock, hurt), card);
                break;
            case "raid":
                var raider = (Permanent)_game.Place(Alice, "Memnite");
                _game.SetTurn(Alice, StepStateType.DeclareAttackers);
                LiveAttack.Announce(LiveAttack.Declare(Alice, Bob, raider));
                LiveAttack.End(Alice);
                script.QueueTargets([Carol]);
                _game.Enter(Alice, InHand());
                break;
            case "blocked":
                var beast = (Permanent)_game.Place(Alice, card);
                var blocker = (Permanent)_game.Place(Carol, "Wall of Stone");
                _game.SetTurn(Alice, StepStateType.DeclareAttackers);
                var combat = LiveAttack.Declare(Alice, Carol, beast);
                LiveAttack.Block(blocker, beast);
                LiveAttack.AnnounceBlocks(combat);
                break;
            case "attack-alone":
                var lone = (Permanent)_game.Place(Alice, card);
                lone.ClearSummoningSickness();
                script.QueueAttackers(new CombatPlan([new(lone, Carol)]));
                await _game.RunTurnAsync(Alice);
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(way), way, card);
        }
        await _game.ResolveAsync();
    }

    private void Tokens(Player seat, int count)
    {
        var model = (Permanent)_game.Place(seat, Bear, ZoneType.Exile);
        using var scope = _game.Game.EnterScope();
        TokenFactory.CreateCopies(model, seat, count, _game.Services.Zones);
    }

    private void Bury(Card card)
    {
        using var scope = _game.Game.EnterScope();
        _game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Graveyard, card.Owner);
    }

    private async Task BeginAsync(Player player, StepStateType step, int turn)
    {
        _game.SetTurn(player, StepStateType.Untap, turn);
        await _game.BeginStepAsync(step);
        await _game.ResolveAsync();
    }

    // Alice controls each Aura on Bob's creature: "its controller" is Bob and "that player" whoever was hit.
    [Theory]
    [InlineData("Funeral March", "0,1,0")]
    [InlineData("Destructive Urge", "0,0,1")]
    public async Task AnAurasSacrificeTriggerNamesTheCreaturesControllerOrTheDamagedPlayer(string card, string lost)
    {
        foreach (var seat in Seats) _game.Place(seat, card == "Funeral March" ? Bear : "Forest");
        var host = (Permanent)_game.Place(Bob, "Colossal Dreadmaw");
        var aura = (Permanent)_game.Place(Alice, card);
        aura.AttachTo(host);
        var given = _game.Record<PermanentSacrificedEvent>();

        if (card == "Funeral March") Bury(host);
        else DamageFunnel.Deal(Carol, 1, host, combat: true);

        await _game.ResolveAsync();

        Seats.Select(seat => given.Count(e => e.SacrificingPlayer == seat)).Should()
            .Equal(lost.Split(',').Select(int.Parse), card);
    }

    [Fact]
    [ThreeSeatProof("Cornered by Black Mages", 2, Each)]
    public async Task TheWizardTheSpellMakesDealsDamageToBothOpponents()
    {
        var spell = _game.Place(Alice, "Cornered by Black Mages", ZoneType.Hand);
        _game.AddMana(Alice, "1BB");
        Assert.True(await _game.CastAsync(Alice, spell, Bob));
        await _game.ResolveAsync();

        var bolt = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.AddMana(Alice, "R");
        Assert.True(await _game.CastAsync(Alice, bolt, Alice));
        await _game.ResolveAsync();

        Seats.Select(seat => seat.LifeTotal).Should().Equal(17, 19, 19);
    }
}
