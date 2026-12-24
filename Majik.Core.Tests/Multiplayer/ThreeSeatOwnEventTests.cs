using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// #4812 — a creature's or permanent's own events (entering, dying, attacking, its controller's steps) at a table of
/// three (CR 102.2, 102.3). The source is Carol's: "each opponent" reaches Alice and Bob, and "an opponent controls" may
/// name either of them and not Carol.
/// </summary>
public class ThreeSeatOwnEventTests
{
    private const OpponentWordings Each = OpponentWordings.EachOpponent;
    private const OpponentWordings An = OpponentWordings.AnOpponent;

    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    [Theory]
    [ThreeSeatCase("Blistergrub", 2, Each, "dies", 2, 0)]
    [ThreeSeatCase("Brotherhood Patriarch", 1, Each, "dies", 2, 2)]
    [ThreeSeatCase("Etched Familiar", 1, Each, "dies", 2, 2)]
    [ThreeSeatCase("Nocturnal Feeder", 2, Each, "dies", 2, 2)]
    [ThreeSeatCase("Debris Beetle", 2, Each, "enters", 3, 3)]
    [ThreeSeatCase("Glidedive Duo", 2, Each, "enters", 2, 2)]
    [ThreeSeatCase("Infectious Horror", 1, Each, "attacks", 2, 0)]
    [ThreeSeatCase("Pulse Tracker", 1, Each, "attacks", 1, 0)]
    [ThreeSeatCase("Drana's Emissary", 2, Each, "upkeep", 1, 1)]
    [ThreeSeatCase("Dogged Pursuit", 1, Each, "end", 1, 1)]
    [ThreeSeatCase("Spirit of Malevolence", 1, Each, "dies", 1, 1)]
    [ThreeSeatCase("Symbiote Spawn", 1, Each, "dies", 2, 2)]
    [ThreeSeatCase("Tattered Mummy", 1, Each, "dies", 2, 0)]
    [ThreeSeatCase("Siege Rhino", 2, Each, "enters", 3, 3)]
    [ThreeSeatCase("Skirmish Rhino", 2, Each, "enters", 2, 2)]
    [ThreeSeatCase("Sneering Shadewriter", 2, Each, "enters", 2, 2)]
    [ThreeSeatCase("Vampire Spawn", 1, Each, "enters", 2, 2)]
    [ThreeSeatCase("Vicious Conquistador", 1, Each, "attacks", 1, 0)]
    public async Task EachOpponentLosesTheLife(string card, string happens, int lost, int gained)
    {
        if (happens == "enters")
        {
            _game.Enter(Carol, card);
            await _game.ResolveAsync();
        }
        else
        {
            var source = (Permanent)_game.Place(Carol, card);
            switch (happens)
            {
                case "dies":
                    _game.Leave(source, ZoneType.Graveyard);
                    await _game.ResolveAsync();
                    break;
                case "attacks":
                    // Alice is attacked and does not block, so she also takes the attacker's damage.
                    source.ClearSummoningSickness();
                    _game.Place(Carol, "Island", ZoneType.Library);
                    _game.SetTurn(Carol);
                    _game.Script(Carol).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, Alice)]));
                    var power = source.GetEffectivePower();
                    await _game.RunTurnAsync(Carol);
                    (Alice.LifeTotal, Bob.LifeTotal, Carol.LifeTotal)
                        .Should().Be((20 - lost - power, 20 - lost, 20 + gained));
                    return;
                default:
                    _game.Place(Carol, "Island", ZoneType.Library);
                    _game.SetTurn(Carol);
                    await _game.BeginStepAsync(happens == "upkeep" ? StepStateType.Upkeep : StepStateType.End);
                    await _game.ResolveAsync();
                    break;
            }
        }

        (Alice.LifeTotal, Bob.LifeTotal, Carol.LifeTotal).Should().Be((20 - lost, 20 - lost, 20 + gained));
    }

    [Theory]
    [ThreeSeatCase("Kraul Whipcracker", 2, An, "Grizzly Bears", true)]
    [ThreeSeatCase("Marshdrinker Giant", 1, An, "Swamp", false)]
    [ThreeSeatCase("Rambunctious Mutt", 1, An, "Sol Ring", false)]
    [ThreeSeatCase("Thundering Broodwagon", 2, An, "Grizzly Bears", false)]
    [ThreeSeatCase("Vengeant Vampire", 2, An, "Grizzly Bears", false)]
    public async Task APermanentOfEitherOpponentMayBeDestroyed(string card, string target, bool token)
    {
        var targets = new[] { Alice, Bob, Carol }.Select(seat =>
        {
            var permanent = (Permanent)_game.Place(seat, target);
            permanent.IsToken = token;
            return permanent;
        }).ToArray();
        var (alices, bobs, carols) = (targets[0], targets[1], targets[2]);
        _game.Script(Carol).QueueTargets([alices]);

        if (card == "Vengeant Vampire") _game.Leave((Permanent)_game.Place(Carol, card), ZoneType.Graveyard);
        else _game.Enter(Carol, card);
        await _game.ResolveAsync();

        _game.Script(Carol).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().BeEquivalentTo(new[] { alices, bobs });
        alices.Zone.Should().Be(ZoneType.Graveyard);
        bobs.Zone.Should().Be(ZoneType.Battlefield);
        carols.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [ThreeSeatCase("Bigfin Bouncer", 1, An)]
    [ThreeSeatCase("Exclusion Mage", 1, An)]
    [ThreeSeatCase("Iceridge Serpent", 1, An)]
    [ThreeSeatCase("Interstellar Effigy", 1, An)]
    [ThreeSeatCase("Pelia, Immortal Innovator", 1, An)]
    [ThreeSeatCase("Riddlemaster Sphinx", 2, An)]
    public async Task ACreatureOfEitherOpponentMayBeReturned(string card)
    {
        var creatures = new[] { Alice, Bob, Carol }.Select(seat => (Permanent)_game.Place(seat, "Grizzly Bears")).ToArray();
        var (alices, bobs, carols) = (creatures[0], creatures[1], creatures[2]);
        _game.Script(Carol).QueueTargets([alices]);
        _game.Script(Carol).QueueYesNo(true);

        _game.Enter(Carol, card);
        await _game.ResolveAsync();

        _game.Script(Carol).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().BeEquivalentTo(new[] { alices, bobs });
        alices.Zone.Should().Be(ZoneType.Hand);
        bobs.Zone.Should().Be(ZoneType.Battlefield);
        carols.Zone.Should().Be(ZoneType.Battlefield);
    }
}
