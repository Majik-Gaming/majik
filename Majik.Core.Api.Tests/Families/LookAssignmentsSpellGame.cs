using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.Core.CardData;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class LookAssignmentsSpellGame : BoardSpellGame
{
    internal const string Key = "look-assignments";
    internal override string Row => Key;
    internal override string Words =>
        "look at the top four cards of your library. Put two of those cards into your hand and the rest into your graveyard";
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords => LookAssignmentsObserver.Mutations(Words);

    [GeneratedRegex(@"\. (?:(?<who>You) lose (?<loss>\d+|X) life|.+ deals (?<damage>\d+) damage to you)\.$")]
    private static partial Regex LifeAfterLook();

    internal static async Task PlayJoined(string name, string printed, int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        LookAssignmentsObserver.Stock(game, you, printed);
        var lifeAfter = LifeAfterLook().Match(printed);
        var look = lifeAfter.Success ? printed[..lifeAfter.Index] : printed.TrimEnd('.');
        var damageFirst = !look.StartsWith("Domain", StringComparison.Ordinal)
            && look.IndexOf(". Look at ", StringComparison.Ordinal) is var cut && cut >= 0
            && look[..cut].Contains("damage to any target", StringComparison.Ordinal);
        if (damageFirst) look = look[(look.IndexOf(". Look at ", StringComparison.Ordinal) + 2)..];
        var observer = new LookAssignmentsObserver(game, you, look);
        observer.Queue();

        var order = new List<string>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move => { if (move.FromZone == ZoneType.Library) order.Add("move"); });
        game.Services.EventBus.Subscribe<LifeChangedEvent>(life => order.Add(life.Player == you ? "you" : "opponent"));
        var mana = EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!;
        var startingLife = you.LifeTotal;
        var opponentLife = game.Bob.LifeTotal;
        if (mana.Contains("{X}", StringComparison.Ordinal))
        {
            var card = game.Place(you, name, ZoneType.Hand);
            await ScenarioKit.CastForX(game, you, card, X, string.Concat(Enumerable.Repeat("{B}", X * 2 + 1)));
        }
        else
            await ScenarioKit.Cast(game, you, name, mana, damageFirst ? [game.Bob] : []);
        await game.ResolveAsync();
        observer.Check();
        if (damageFirst)
        {
            Assert.Equal(opponentLife - 3, game.Bob.LifeTotal);
            Assert.Equal("opponent", order[0]);
        }
        if (lifeAfter.Success)
        {
            var amount = lifeAfter.Groups["loss"].Success ? lifeAfter.Groups["loss"].Value : lifeAfter.Groups["damage"].Value;
            Assert.Equal(startingLife - (amount == "X" ? X : int.Parse(amount, CultureInfo.InvariantCulture)), you.LifeTotal);
            Assert.Equal("you", order[^1]);
            Assert.Contains("move", order);
        }
    }

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var observers = casters.Distinct().Select(caster =>
        {
            LookAssignmentsObserver.Stock(game, caster, words);
            var observer = new LookAssignmentsObserver(game, caster, words);
            observer.Queue();
            return observer;
        }).ToArray();
        return new(() => "cards placed", "cards placed")
        {
            Then = () =>
            {
                foreach (var observer in observers) observer.Check();
                return Task.CompletedTask;
            },
        };
    }
}

[Trait("Category", "Guard")]
public sealed class LookAssignmentsSpellProofTests(ITestOutputHelper output)
{
    private const string Family = InstructionSpellFamily.FamilyName;
    private const string Proof = "line." + Family;
    private const string Row = LookAssignmentsSpellGame.Key;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Proof, Scenario.Baseline, Partition = Row)]
    public Task ThePrintedNumberGoesToHand() =>
        ProofRunner.For(new InstructionSpellProof()).Baseline(new LineReading(Family, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Proof, Scenario.ControlChange, Partition = Row)]
    public Task UsesTheCastersLibrary() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Proof, Scenario.ThreeSeats, Partition = Row)]
    public Task AtThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Proof, Scenario.Copy, Partition = Row)]
    public Task CopyUsesItsControllersLibrary() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Proof, Scenario.LastKnownInformation, Partition = Row)]
    public Task CounteredThenCastAgain() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Proof, Scenario.Replacement, Partition = Row)]
    public Task ReplacementRedirectsTheGraveyardRemainder() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, (name, variant) => Game.Play(name, variant, 4, restInPeace: true), output);

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, scenario) => Game.PlayCard(name, scenario), output);
}
