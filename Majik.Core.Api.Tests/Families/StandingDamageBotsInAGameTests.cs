using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What both bots do where a permanent prevents damage for as long as it is there (CR 611.3, 615.1).</summary>
public sealed class StandingDamageBotsInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATriggerAimsItsDamageAtTheCreatureItReaches(bool shipped)
    {
        using var game = Table(4);
        var shielded = Put(game, game.Bob, "Cho-Manno, Revolutionary");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Flametongue Kavu", ZoneType.Hand);
        await PlayAsync(game, shipped, "Mountain", "Mountain", "Mountain", "Mountain");

        Assert.Equal(ZoneType.Graveyard, bears.Zone);
        Assert.Equal(ZoneType.Battlefield, shielded.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATriggerThatMustHaveATargetSparesTheBotsOwnCreature(bool shipped)
    {
        using var game = Table(4);
        Put(game, game.Bob, "Cho-Manno, Revolutionary");
        var kavu = game.Place(game.Alice, "Flametongue Kavu", ZoneType.Hand);
        await PlayAsync(game, shipped, "Mountain", "Mountain", "Mountain", "Mountain");

        Assert.Equal(ZoneType.Battlefield, kavu.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachTargetOfASpellIsOneItsDamageReaches(bool shipped)
    {
        using var game = Table(2);
        Put(game, game.Bob, "Cho-Manno, Revolutionary");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Searing Blaze", ZoneType.Hand);
        var hits = game.Record<DamageDealtEvent>();
        await PlayAsync(game, shipped, "Mountain", "Mountain");

        Assert.Contains(hits, hit => ReferenceEquals(hit.TargetCard, bears));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AFightIsHeldWhenItsDamageReachesNothing(bool shipped, bool another)
    {
        using var game = Table(4);
        var shielded = Put(game, game.Bob, "Cho-Manno, Revolutionary");
        game.Services.Effects.Register(PtEffects.PumpUntilNextTurnOf(shielded, 3, 0, game.Carol));
        var bears = another ? Put(game, game.Bob, "Grizzly Bears") : null;
        var fighter = Put(game, game.Alice, "Rumbling Baloth");
        fighter.Tap();
        var spell = game.Place(game.Alice, "Prey Upon", ZoneType.Hand);
        await PlayAsync(game, shipped, "Forest");

        Assert.Equal(ZoneType.Battlefield, fighter.Zone);
        Assert.Equal(another ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
        if (bears is not null) Assert.Equal(ZoneType.Graveyard, bears.Zone);
    }

    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, false)]
    [InlineData(false, 4, false)]
    [InlineData(true, 4, false)]
    [InlineData(false, 2, true)]
    [InlineData(true, 2, true)]
    [InlineData(false, 4, true)]
    [InlineData(true, 4, true)]
    public async Task APlayerNoDamageReachesIsNotAttacked(bool shipped, int seats, bool redirect)
    {
        using var game = Table(seats);
        if (redirect)
        {
            var host = Put(game, game.Bob, "Darksteel Myr");
            host.Tap();
            Put(game, game.Bob, "Pariah").AttachTo(host);
        }
        else game.Place(game.Bob, "Spirit of Resistance");
        foreach (var name in new[] { "Savannah Lions", "Fugitive Wizard", "Typhoid Rats", "Raging Goblin", "Grizzly Bears" })
            Put(game, game.Bob, name).Tap();
        // Three points of life look like a kill to a sum that doesn't ask what arrives.
        game.Bob.LifeTotal = 3;
        Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Alice, "Hill Giant");
        var attacked = new List<Guid>();
        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(declared =>
            attacked.AddRange(declared.Combat.Attacks.Select(attack => attack.Target.DefendingPlayer)));
        await PlayAsync(game, shipped);

        Assert.DoesNotContain(game.Bob.Id, attacked);
        Assert.Equal(seats == 4 ? 2 : 0, attacked.Count);
    }

    [Theory]
    [InlineData(false, "Muzzle")]
    [InlineData(true, "Muzzle")]
    [InlineData(false, "Temporal Isolation")]
    [InlineData(true, "Temporal Isolation")]
    public async Task ACreatureThatDealsNoDamageGetsNoEquipmentAndNoPump(bool shipped, string aura)
    {
        using var game = Table(2);
        var silenced = Put(game, game.Alice, "Rumbling Baloth");
        Put(game, game.Bob, aura).AttachTo(silenced);
        Put(game, game.Bob, "Grizzly Bears");
        Put(game, game.Alice, "Raging Goblin");
        var splitter = Put(game, game.Alice, "Bonesplitter");
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        await PlayAsync(game, shipped, "Forest", "Forest");

        Assert.False(silenced.IsTapped);
        Assert.NotSame(silenced, splitter.AttachedTo);
        Assert.Equal(ZoneType.Hand, growth.Zone);
    }

    // CR 616.1. A doubler is used up as little as a standing shield: the hits of one decision are remembered beside it too.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADoublerDoesNotMultiplyTheForecastSearches(bool shipped)
    {
        using var game = Table(4);
        foreach (var seat in game.Players)
        {
            game.SetAgent(seat, Bot(seat, shipped));
            for (var i = 0; i < 10; i++)
            {
                var creature = Put(game, seat, i < 4 ? "Charging Monstrosaur" : "Hill Giant");
                if (i < 3 && seat != game.Alice) creature.Tap();
            }
            foreach (var shield in new[] { "Urza's Armor", "Bubble Matrix", "Orbs of Warding" }) game.Place(seat, shield);
        }
        game.Place(game.Alice, "Dictate of the Twin Gods");
        var searches = 0;
        game.Services.Replacements.MeasureDamagePreview = () => searches++;
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 5);

        Assert.InRange(searches, 1, 4_000);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotKeepsItsManaWhenNoSpellIsDealingDamage(bool shipped)
    {
        using var game = Table(4);
        var aegis = Put(game, game.Alice, "Aegis of Honor");
        var activations = game.Record<AbilityActivatedEvent>();
        await PlayAsync(game, shipped, "Plains");
        Assert.DoesNotContain(activations, e => ReferenceEquals(e.Ability.Source, aegis));
    }

    private static async Task PlayAsync(TestGame game, bool shipped, params string[] lands)
    {
        foreach (var land in lands) game.Place(game.Alice, land);
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));
        await game.RunTurnAsync(game.Alice);
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static IPlayerAgent Bot(Player player, bool shipped) =>
        shipped ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: 31)) : new HeuristicBotAgent();

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest"]);
        var extra = seats == 4 ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra);
    }
}
