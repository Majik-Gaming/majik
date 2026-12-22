using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Which damage and which controller a row of the turn's damage records, read by the printed line.</summary>
public sealed partial class DamageByControllerInAGameTests
{
    private static async Task LeaveAndResolve(TestGame game, Permanent wurm)
    {
        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();
    }

    private static async Task AssertDrawnAfterLeaving(TestGame game, Permanent wurm, int[] drawn)
    {
        var before = Hands(game);
        await LeaveAndResolve(game, wurm);
        Assert.Equal(drawn, Hands(game).Zip(before, (now, then) => now - then));
    }

    // CR 614.9. Redirected damage is dealt to the object it reaches, by the same source.
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task RedirectedDamageCountsForWhatItReaches(bool spell, bool ontoIt)
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        var other = (Permanent)game.Place(game.Players[3], "Craw Wurm");
        var (aimed, reached) = ontoIt ? (other, wurm) : (wurm, other);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetCreature, aimed),
            (intent, _) => intent with { TargetCreature = reached }));
        var dealer = game.Players[0];
        if (spell)
        {
            game.SetTurn(dealer);
            game.AddMana(dealer, "R");
            Assert.True(await game.CastAsync(dealer, game.Place(dealer, "Shock", ZoneType.Hand), aimed));
            await game.ResolveAsync();
        }
        else Damage(game, aimed, 2, Bears(game, dealer));

        await AssertDrawnAfterLeaving(game, wurm, [ontoIt ? 2 : 0, 0, 0, 0]);
    }

    // CR 615.7. Only the damage a shield leaves was dealt.
    [Fact]
    public async Task DamagePreventedInPartCountsForTheRest()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(wurm, 2));
        Damage(game, wurm, 5, Bears(game, game.Players[1]));

        await AssertDrawnAfterLeaving(game, wurm, [0, 3, 0, 0]);
    }

    // CR 113.7a, 608.2h. The source was sacrificed as a cost: whoever controlled it as it left dealt the damage.
    [Fact]
    public async Task ASacrificedSourceCountsForItsLastController()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        var controller = game.Players[1];
        var fanatic = ControlledNotOwned.Put(game, game.Players[0], controller, "Mogg Fanatic");
        game.SetTurn(controller);
        Assert.True(await game.ActivateAsync(controller, fanatic.Abilities.OfType<ActivatedAbility>().Single(), wurm));
        Assert.Equal(ZoneType.Graveyard, fanatic.Zone);
        await game.ResolveAsync();

        await AssertDrawnAfterLeaving(game, wurm, [0, 1, 0, 0]);
    }

    // CR 707.10. A copy of a spell is controlled by the player who put it on the stack.
    [Fact]
    public async Task ACopiedSpellCountsForTheControllerOfTheCopy()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        var (caster, copier) = (game.Players[0], game.Players[1]);
        game.SetTurn(caster);
        game.AddMana(caster, "R");
        Assert.True(await game.CastAsync(caster, game.Place(caster, "Lightning Bolt", ZoneType.Hand), wurm));
        var bolt = Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>());
        game.AddMana(copier, "RR");
        Assert.True(await game.CastAsync(copier, game.Place(copier, "Reverberate", ZoneType.Hand), bolt));
        game.Script(copier).QueueTargets([wurm]);
        await game.ResolveAsync();

        await AssertDrawnAfterLeaving(game, wurm, [3, 3, 0, 0]);
    }

    // CR 120.4. Damage one instruction deals to several recipients is committed as a group; each row names the controller.
    [Fact]
    public async Task DamageDealtToEachCreatureCountsForItsController()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        var other = (Permanent)game.Place(game.Players[3], "Craw Wurm");
        var caster = game.Players[1];
        game.SetTurn(caster);
        game.AddMana(caster, "RR");
        Assert.True(await game.CastAsync(caster, game.Place(caster, "Pyroclasm", ZoneType.Hand)));
        await game.ResolveAsync();
        Assert.Equal((2, 2), (wurm.MarkedDamage, other.MarkedDamage));

        await AssertDrawnAfterLeaving(game, wurm, [0, 2, 0, 0]);
    }

    // CR 109.5, 510.2. Its own controller is one of the players, and combat damage dealt at once is a row for each source.
    [Fact]
    public async Task ItsOwnControllersSourcesCountToo()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        using (game.Game.EnterScope())
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(wurm, 1, Bears(game, game.Players[2]), combat: true);
            DamageFunnel.Deal(wurm, 2, Bears(game, game.Players[3]), combat: true);
            DamageFunnel.Deal(wurm, 3, Bears(game, game.Players[3]), combat: true);
        }

        await AssertDrawnAfterLeaving(game, wurm, [0, 0, 1, 5]);
    }

    // CR 101.4, 121.2, 121.2c. Turn order from the active player, one number each; a player with none makes no draw to replace.
    [Fact]
    public async Task PlayersDrawInTurnOrderAndANumberOfZeroIsNoDraw()
    {
        using var game = FourSeats();
        game.SetTurn(game.Players[1]);
        var wurm = Wurm(game, game.Players[2]);
        Damage(game, wurm, 1, Bears(game, game.Players[0]));
        Damage(game, wurm, 2, Bears(game, game.Players[1]));
        Damage(game, wurm, 3, Bears(game, game.Players[3]));
        var counts = new List<string>();
        game.Services.Replacements.Register(new LambdaReplacement<DrawCountIntent>(
            (_, _) => true, (intent, _) => { counts.Add($"{intent.Player.Name} {intent.Count}"); return intent; }));
        var expected = new[] { (1, 2), (3, 3), (0, 1) }.Select(row => $"{game.Players[row.Item1].Name} {row.Item2}").ToArray();

        await LeaveAndResolve(game, wurm);

        Assert.Equal(expected, counts);
    }

    [Theory]
    [InlineData("When ~ dies, each player draws cards equal to the amount of damage dealt to ~ this turn by sources they controlled.")]
    [InlineData("Whenever ~ leaves the battlefield, each player draws cards equal to the amount of damage dealt to ~ this turn by sources they controlled.")]
    [InlineData("When ~ leaves the battlefield, each opponent draws cards equal to the amount of damage dealt to ~ this turn by sources they controlled.")]
    [InlineData("When ~ leaves the battlefield, you draw cards equal to the amount of damage dealt to ~ this turn by sources they controlled.")]
    [InlineData("When ~ leaves the battlefield, each player may draw cards equal to the amount of damage dealt to ~ this turn by sources they controlled.")]
    [InlineData("When ~ leaves the battlefield, each player draws cards equal to the amount of combat damage dealt to ~ this turn by sources they controlled.")]
    [InlineData("When ~ leaves the battlefield, each player draws cards equal to the amount of damage dealt by ~ this turn by sources they controlled.")]
    [InlineData("When ~ leaves the battlefield, each player draws cards equal to the amount of damage dealt to ~ this turn by creatures they controlled.")]
    [InlineData("When ~ leaves the battlefield, each player draws cards equal to the amount of damage dealt to ~ this turn by sources they control.")]
    [InlineData("When ~ leaves the battlefield, each player draws cards equal to the amount of damage dealt to ~ by sources they controlled.")]
    [InlineData("When ~ leaves the battlefield, each player draws cards equal to the amount of damage dealt to ~ this turn.")]
    [InlineData("When ~ leaves the battlefield, each player draws cards equal to the amount of damage dealt to another creature this turn by sources they controlled.")]
    [InlineData("When another creature leaves the battlefield, each player draws cards equal to the amount of damage dealt to another creature this turn by sources they controlled.")]
    [InlineData("When ~ leaves the battlefield, if it was attacking, each player draws cards equal to the amount of damage dealt to ~ this turn by sources they controlled.")]
    public void ANearMissIsNotRead(string line) => Assert.Null(ReadOn("Probe", line));

    [Theory]
    [InlineData("Probe", "Probe")]
    [InlineData("Probe", "this creature")]
    public void TheLineIsReadOnAnyCardThatNamesItself(string name, string self)
    {
        const string line = "When ~ leaves the battlefield, each player draws cards equal to the amount of damage dealt to ~ this turn by "
            + "sources they controlled.";
        Assert.NotNull(ReadOn(name, line.Replace("~", self, StringComparison.Ordinal)));
        Assert.Null(ReadOn(name, line.Replace("~", Grothama, StringComparison.Ordinal)));
    }

    private static LineReading? ReadOn(string name, string line)
    {
        var card = new CardEntity
        {
            Name = name, ManaCost = "{3}{G}{G}", TypeLine = "Creature — Wurm", Power = "10", Toughness = "8",
            OracleText = line.Replace("~", name, StringComparison.Ordinal),
        };
        return new TriggeredLineFamily().Read(card, Assert.Single(PrintedLines.Of(card), printed => printed.Number > 0));
    }

    // The history is replayed, not saved: with the trigger on the stack, a restored game has the same rows and draws the same.
    [Fact]
    public async Task ASavedGameReplaysTheDamageAndTheDraws()
    {
        var table = Position();
        using var facade = table.Facade;
        var wurm = (Permanent)table.In(table.Bob, ZoneType.Battlefield, Grothama);
        var bolt = table.In(table.Alice, ZoneType.Hand, "Lightning Bolt");
        var unsummon = table.In(table.Alice, ZoneType.Hand, "Unsummon");
        var dealtTo = wurm.Ref;
        table.PreferTargets.Add(wurm.InstanceId);
        GameSnapshot? saved = null, drawn = null;
        var held = 0;
        await table.RunAsync(prompt =>
        {
            if (facade.LiveStack.Top is TriggeredAbility && saved is null)
            {
                saved = facade.SaveSnapshot();
                held = table.Alice.Zones.Hand.Count;
            }
            if (!table.AliceTurn || !table.IsMain || !facade.LiveStack.IsEmpty) return null;
            if (bolt.Zone == ZoneType.Hand) return LiveTable.Cast(bolt);
            if (unsummon.Zone == ZoneType.Hand) return LiveTable.Cast(unsummon);
            if (drawn is not null) return null;
            drawn = facade.SaveSnapshot();
            Assert.Equal(held + 3, table.Alice.Zones.Hand.Count);
            return null;
        });
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(drawn);
        Assert.Equal(3, facade.Services.TurnState.DamageDealtToBy(dealtTo, facade.Alice.Id));

        using (var pending = await Replay(saved))
        {
            Assert.IsType<TriggeredAbility>(pending.LiveStack.Top);
            Assert.Equal(3, DealtByAlice(pending));
            Assert.Equal(held, pending.Alice.Zones.Hand.Count);
        }
        using var finished = await Replay(drawn);
        Assert.Equal(held + 3, finished.Alice.Zones.Hand.Count);

        static int DealtByAlice(GameFacade game)
        {
            var source = Assert.IsType<TriggeredAbility>(game.LiveStack.Top).SourceObject!.Value;
            return game.Services.TurnState.DamageDealtToBy(source, game.Alice.Id);
        }

        static Task<GameFacade> Replay(GameSnapshot snapshot) =>
            GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);

        static LiveTable Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: ["Lightning Bolt", "Unsummon"], Battlefield: ["Mountain", "Island"]), new Seat());
            table.KeepOpeningHands = true;
            var definition = CardDefinition.Creature(Grothama, "{3}{G}{G}", 10, 8)
                .WithAbility(TriggeredLineFamily.Frame(PrintedReading())!);
            table.Facade.Game.Place(table.Bob, DefinitionBuild.Build(definition.Build(), table.Bob), ZoneType.Battlefield);
            return table;
        }
    }
}
