using System.Text.RegularExpressions;
using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A spell that damages its controller after its first instruction (CR 120.3a, 608.2b–c), and creatures that
/// answer with the damage they were dealt (CR 603.2, 120.3e).</summary>
[OwnCardRows("each spell's damage to its controller is played with its target there, gone, and at a fatal life total")]
public sealed partial class SelfDamageSpellAndDamageWatcherGames
{
    private static TestGame Four() => At(4);

    private static TestGame At(int seats)
    {
        var game = seats == 2 ? new TestGame(playersGame: true) : new TestGame(carol: new(), dave: new(), playersGame: true);
        NodePilot.Table.Count();
        return game;
    }

    [Fact]
    public void JoinedDamageUsesOneNameEvenWhenOnlyTheConditionalStepRetainsIt()
    {
        const string words = "Falling Embers deals 5 damage to any target. If you control no Dragons, Falling Embers deals 2 damage to you.";
        var card = new CardEntity { Name = "Falling Embers", TypeLine = "Instant", OracleText = words };
        var family = new OrderedStepsSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, words));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        Assert.NotNull(((IAbilitySourceWriter)family).TryWriteSpell(spell, card.Name));
    }

    [GeneratedRegex(@"^(?:(?<all>Destroy|Exile) (?<two>two )?target [^.]+|.+ deals (?<hit>\d+) damage to any target)\. (?<none>If you control no Dragons, )?.+ deals (?<self>\d+) damage to you\.$")]
    private static partial Regex Spell();

    /// <summary>A removal or damage spell that then damages its controller: the words the family's own game plays.</summary>
    internal static Match Plays(string printed) => Spell().Match(printed);

    internal static async Task Play(string name, Match words, int seats)
    {
        foreach (var dragon in words.Groups["none"].Success ? new[] { false, true } : [false])
        {
            using var game = At(seats);
            var (you, foe) = (game.Alice, game.Players[^1]);
            Permanent[] targets = [.. Enumerable.Range(0, words.Groups["two"].Success ? 2 : 1)
                .Select(_ => (Permanent)game.Place(foe, "Hill Giant"))];
            var other = (Permanent)game.Place(foe, "Hill Giant");
            if (dragon) game.Place(you, "Shivan Dragon");
            var hits = game.Record<DamageDealtEvent>();
            game.SetTurn(you);
            game.Script(you).QueueTargets([.. targets]);
            game.AddMana(you, "4BBBRRR");
            Assert.True(await game.CastAsync(you, game.Place(you, name, ZoneType.Hand)));
            await game.ResolveAsync();

            var zone = words.Groups["all"].Value == "Exile" ? ZoneType.Exile : ZoneType.Graveyard;
            Assert.All(targets, target => Assert.Equal(zone, target.Zone));
            Assert.Equal(ZoneType.Battlefield, other.Zone);
            // CR 608.2c: what the spell does to its target comes first, then the damage to its controller.
            List<int> expected = [];
            if (words.Groups["hit"].Success) expected.Add(int.Parse(words.Groups["hit"].Value));
            if (!dragon) expected.Add(int.Parse(words.Groups["self"].Value));
            Assert.Equal(expected, hits.Select(hit => hit.Amount));
            Assert.Equal(20 - (dragon ? 0 : expected[^1]), you.LifeTotal);
            Assert.All(game.Players.Skip(1), seat => Assert.Equal(20, seat.LifeTotal));
        }
    }

    private static IPlayerAgent Bot(Player p, bool client) =>
        client ? BotSeat.Create(p, "Default", 5, "heuristic") : new HeuristicBotAgent();

    [Theory]
    [InlineData("Aftershock", 3, false)]
    [InlineData("Aftershock", 3, true)]
    [InlineData("Ashes to Ashes", 5, false)]
    [InlineData("Ashes to Ashes", 5, true)]
    [InlineData("Sarkhan's Rage", 2, false)]
    [InlineData("Sarkhan's Rage", 2, true)]
    public async Task TheSpellDamagesItsControllerWhileATargetIsLeft(string name, int damage, bool firstTargetLeaves)
    {
        using var game = Four();
        var (you, foe) = (game.Alice, game.Players[2]);
        var first = (Permanent)game.Place(foe, "Hill Giant");
        var second = (Permanent)game.Place(foe, "Hill Giant");
        var hits = game.Record<DamageDealtEvent>();
        game.SetTurn(you);
        game.AddMana(you, "4BBBRRR");
        var spell = game.Place(you, name, ZoneType.Hand);
        var pair = name == "Ashes to Ashes";
        game.Script(you).QueueTargets(pair ? [first, second] : [first]);
        Assert.True(await game.CastAsync(you, spell), string.Join("; ", game.Script(you).ActionsReversed));
        if (firstTargetLeaves) game.Leave(first, ZoneType.Hand);

        await game.ResolveAsync();

        var stopped = firstTargetLeaves && !pair;
        Assert.Equal(20 - (stopped ? 0 : damage), you.LifeTotal);
        Assert.Equal(stopped ? 0 : 1, hits.Count(hit => hit.TargetPlayer == you && hit.SourceCard == spell));
        Assert.Equal(firstTargetLeaves ? ZoneType.Hand : pair ? ZoneType.Exile : ZoneType.Graveyard, first.Zone);
        Assert.Equal(pair ? ZoneType.Exile : ZoneType.Battlefield, second.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADragonThatDiesOfTheRageIsStillThereForItsQuestion(int seats)
    {
        using var game = At(seats);
        var you = game.Alice;
        var dragon = (Permanent)game.Place(you, "Shivan Dragon");
        game.SetTurn(you);
        game.AddMana(you, "4R");
        // CR 704.3: the lethally damaged Dragon leaves only after the whole spell.
        Assert.True(await game.CastAsync(you, game.Place(you, "Sarkhan's Rage", ZoneType.Hand), dragon));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, dragon.Zone);
        Assert.Equal(20, you.LifeTotal);
    }

    [Theory]
    [InlineData("Aftershock", 3)]
    [InlineData("Ashes to Ashes", 5)]
    [InlineData("Sarkhan's Rage", 2)]
    public async Task NeitherBotTakesItsOwnLastLife(string name, int damage)
    {
        foreach (var client in new[] { false, true })
            foreach (var life in new[] { damage, damage + 1, 20 })
            {
                using var game = Four();
                var (you, foe) = (game.Alice, game.Players[2]);
                game.Place(foe, "Hill Giant");
                game.Place(foe, "Hill Giant");
                for (var i = 0; i < 9; i++) game.Place(you, "Island", ZoneType.Library);
                game.SetTurn(you);
                game.AddMana(you, "4BBBRRR");
                you.LifeTotal = life;
                var spell = game.Place(you, name, ZoneType.Hand);
                var action = await Bot(you, client).ChoosePriorityActionAsync(game.Context(you));
                var casts = action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, spell);
                Assert.True(casts == life > damage, $"client {client}, life {life}: {action}");
            }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCaptainMentorsAndAnswersAnyDamageWithAsMuch(int seats)
    {
        using var game = At(seats);
        var (you, foe) = (game.Alice, game.Players[^1]);
        var captain = (Permanent)game.Place(you, "Truefire Captain");
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        captain.ClearSummoningSickness();
        bear.ClearSummoningSickness();
        game.Place(you, "Plains", ZoneType.Library);
        game.Script(you).QueueAttackers(new CombatPlan([new(captain, foe), new(bear, foe)]));
        game.Script(you).QueueTargets([bear]);
        await game.RunTurnAsync(you);
        Assert.Equal(1, bear.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(20 - 4 - 3, foe.LifeTotal);

        // Lethal damage: the ability still triggers and deals all of it (CR 603.2, 704.3).
        game.SetTurn(foe);
        game.AddMana(foe, "R");
        game.Script(you).QueueTargets([foe]);
        Assert.True(await game.CastAsync(foe, game.Place(foe, "Lightning Bolt", ZoneType.Hand), captain));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, captain.Zone);
        Assert.Equal(20 - 4 - 3 - 3, foe.LifeTotal);
    }

    [Theory]
    [InlineData("Wall of Essence", 2)]
    [InlineData("Wall of Essence", 4)]
    [InlineData("Wall of Souls", 2)]
    [InlineData("Wall of Souls", 4)]
    public async Task TheWallsAnswerCombatDamageOnceAndNoOtherDamage(string name, int seats)
    {
        using var game = At(seats);
        var (you, foe) = (game.Alice, game.Players[^1]);
        var wall = (Permanent)game.Place(you, name);
        Assert.True(wall.HasEffectiveKeyword("Defender"));
        Assert.False(BlockLegality.CanAttack(wall, out _, game.Services.Effects));
        game.SetTurn(foe);
        game.AddMana(foe, "R");
        Assert.True(await game.CastAsync(foe, game.Place(foe, "Shock", ZoneType.Hand), wall));
        await game.ResolveAsync();
        Assert.Equal((20, 20), (you.LifeTotal, foe.LifeTotal));

        var giant = (Permanent)game.Place(foe, "Hill Giant");
        giant.ClearSummoningSickness();
        game.Place(foe, "Mountain", ZoneType.Library);
        game.Script(foe).QueueAttackers(new CombatPlan([new(giant, you)]));
        game.Script(you).QueueBlockers(new BlockPlan([new(wall, giant)]));
        if (name == "Wall of Souls") game.Script(you).QueueTargets([foe]);
        await game.RunTurnAsync(foe);
        Assert.Equal(name == "Wall of Souls" ? (20, 17) : (23, 20), (you.LifeTotal, foe.LifeTotal));
    }
}
