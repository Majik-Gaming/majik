using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>Who a sweep reaches at three seats: opponents are both other seats (CR 102.2), and "defending player" is the
/// attacked one alone (CR 508.5).</summary>
public sealed class GroupDamageSentencesThreeSeatTests
{
    private enum Play { Enters, IsCast, Attacks }

    /// <param name="Seats">The seats dealt damage, by position: the caster is 0.</param>
    /// <param name="Bears">The seats whose creature without flying is dealt damage.</param>
    /// <param name="Angels">The seats whose creature with flying is.</param>
    private sealed record Sweep(Play Play, int[] Seats, int[] Bears, int[] Angels, string? Target = null, int Gain = 0);

    private static readonly int[] Both = [1, 2];
    private static readonly int[] All = [0, 1, 2];
    private static readonly int[] Third = [2];

    private static readonly Dictionary<(string Card, int Line), Sweep> Table = new()
    {
        [("Boomerang, Blade Flinger", 1)] = new(Play.Attacks, Both, [], [], Gain: 1),
        [("Dagger Caster", 1)] = new(Play.Enters, Both, Both, Both),
        [("Devastate", 1)] = new(Play.IsCast, All, All, All, Target: "Forest"),
        [("End the Festivities", 1)] = new(Play.IsCast, Both, Both, Both),
        [("Extended Absence", 1)] = new(Play.IsCast, Both, [], [], Target: "Craw Wurm", Gain: 1),
        [("Goblin Chainwhirler", 2)] = new(Play.Enters, Both, Both, Both),
        [("Gouged Zealot", 2)] = new(Play.Attacks, [], Third, Third),
        [("Khan, Despot by Design", 2)] = new(Play.Enters, Both, Both, Both),
        [("Ronin Cliffrider", 2)] = new(Play.Attacks, [], Third, Third),
        [("Sagittars' Volley", 1)] = new(Play.IsCast, [], [], Both, Target: "Wind Drake"),
        [("Scalding Salamander", 1)] = new(Play.Attacks, [], Third, []),
        [("Scouring Sands", 1)] = new(Play.IsCast, [], Both, Both),
        [("Swathcutter Giant", 2)] = new(Play.Attacks, [], Third, Third),
        [("Tectonic Hazard", 1)] = new(Play.IsCast, Both, Both, Both),
    };

    public static IEnumerable<(string Card, int Number, OpponentWordings Wordings)> Lines() =>
        from row in Table.Keys
        let card = EmbeddedCardRepository.Shared.GetByName(row.Card)!
        let line = PrintedLines.Of(card).Single(line => line.Number == row.Line)
        select (row.Card, row.Line, OpponentWording.Of(line.Text));

    [Theory]
    [ThreeSeatPrintedLines(nameof(Lines))]
    public async Task TheSweepReachesTheSeatsItsWordsName(string name, int number)
    {
        var sweep = Table[(name, number)];
        var seat = new TestSeat(Deck: ["Island"]);
        using var game = new TestGame(seat, seat, seat);
        var caster = game.Alice;
        var bears = game.Players.Select(player => (Permanent)game.Place(player, "Grizzly Bears")).ToArray();
        var angels = game.Players.Select(player => (Permanent)game.Place(player, "Serra Angel")).ToArray();
        // The third seat's, so that a two-player shortcut would miss it.
        var target = sweep.Target is { } named ? game.Place(game.Carol, named) : null;
        var damage = game.Record<DamageDealtEvent>();
        game.Script(caster).QueueYesNo(true);

        if (sweep.Play == Play.Enters) await game.EnterAsync(caster, name);
        else if (sweep.Play == Play.IsCast)
        {
            var spell = EmbeddedCardRepository.Shared.GetByName(name)!;
            game.AddMana(caster, spell.ManaCost!);
            Assert.True(await game.CastAsync(caster, game.Place(caster, name, ZoneType.Hand),
                target is null ? [] : [target]));
        }
        else
        {
            var attacker = (Permanent)game.Place(caster, name);
            attacker.ClearSummoningSickness();
            // CR 207.2c: delirium's four card types.
            foreach (var card in new[] { "Sol Ring", "Grizzly Bears", "Forest", "Opt" })
                game.Place(caster, card, ZoneType.Graveyard);
            game.Script(caster).QueueAttackers(new CombatPlan([new(attacker, game.Carol)]));
            await game.RunTurnAsync(caster);
        }
        await game.ResolveAsync();

        var expected = sweep.Seats.Select(i => (object)game.Players[i])
            .Concat(sweep.Bears.Select(i => (object)bears[i]))
            .Concat(sweep.Angels.Select(i => (object)angels[i]))
            .ToArray();
        // Combat damage is another event type, so these are the sweep's alone.
        Assert.Equal(expected.Length, damage.Count);
        Assert.All(expected, hit => Assert.Equal(1,
            Assert.Single(damage, dealt => ReferenceEquals((object?)dealt.TargetPlayer ?? dealt.TargetCard, hit)).Amount));
        if (sweep.Gain > 0) Assert.Equal(20 + sweep.Gain, caster.LifeTotal);
    }
}
