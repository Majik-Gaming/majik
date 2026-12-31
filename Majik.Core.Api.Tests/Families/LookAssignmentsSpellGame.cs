using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.Core.CardData;
using Majik.Core.ValueObjects;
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

    [GeneratedRegex(@"\. (?:You (?<verb>lose|gain) (?<life>\d+|X) life|[^.]+ deals (?<damage>\d+) damage to you)\.$")]
    private static partial Regex LifeAfterLook();

    [GeneratedRegex(@"^.+ deals (?<damage>\d+) damage to any target\. ")]
    private static partial Regex DamageBeforeLook();

    internal static async Task PlayJoined(string name, string printed, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        LookAssignmentsObserver.Stock(game, you, printed);
        var lifeAfter = LifeAfterLook().Match(printed);
        var look = lifeAfter.Success ? printed[..lifeAfter.Index] : printed.TrimEnd('.');
        var selfExile = look.EndsWith($". Exile {name}", StringComparison.Ordinal);
        if (selfExile) look = look[..look.LastIndexOf(". Exile ", StringComparison.Ordinal)];
        var damageFirst = DamageBeforeLook().Match(look);
        if (damageFirst.Success) look = look[damageFirst.Length..];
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
            await ScenarioKit.CastForX(game, you, card, X, mana.Replace("{X}", $"{{{X}}}", StringComparison.Ordinal));
        }
        else
            await ScenarioKit.Cast(game, you, name, mana, damageFirst.Success ? [game.Bob] : []);
        await game.ResolveAsync();
        observer.Check();
        if (selfExile) Assert.Contains(you.Zones.Exile.CardsView, card => card.Name == name);
        if (damageFirst.Success)
        {
            var damage = int.Parse(damageFirst.Groups["damage"].Value, CultureInfo.InvariantCulture);
            Assert.Equal(opponentLife - damage, game.Bob.LifeTotal);
            Assert.Equal("opponent", order[0]);
        }
        if (lifeAfter.Success)
        {
            var amount = lifeAfter.Groups["life"].Success ? lifeAfter.Groups["life"].Value : lifeAfter.Groups["damage"].Value;
            var delta = amount == "X" ? X : int.Parse(amount, CultureInfo.InvariantCulture);
            Assert.Equal(startingLife + (lifeAfter.Groups["verb"].Value == "gain" ? delta : -delta), you.LifeTotal);
            Assert.Equal("you", order[^1]);
            Assert.Contains("move", order);
        }
    }

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        ArrangeLooks(game, casters, words, null);

    private protected override Board ArrangePrinted(TestGame game, IReadOnlyList<Player> casters, Player foe,
        CardEntity card, string words) => ArrangeLooks(game, casters, words, words.Contains("amount of mana spent", StringComparison.Ordinal)
            ? ManaCost.Parse(card.ManaCost!).CheapestTotal : null);

    private static Board ArrangeLooks(TestGame game, IReadOnlyList<Player> casters, string words, int? paid)
    {
        var observers = casters.Distinct().Select((caster, index) =>
        {
            LookAssignmentsObserver.Stock(game, caster, words);
            var observer = new LookAssignmentsObserver(game, caster, words, count: index == 0 ? paid : paid is null ? null : 0);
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

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Proof, Scenario.ControlChange, Partition = Row)]
    public Task UsesTheCastersLibrary() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Proof, Scenario.ThreeSeats, Partition = Row)]
    public Task AtThreeSeats() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Proof, Scenario.Copy, Partition = Row)]
    public Task CopyUsesItsControllersLibrary() => Sweep(Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Proof, Scenario.LastKnownInformation, Partition = Row)]
    public Task CounteredThenCastAgain() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(Proof, Scenario.Replacement, Partition = Row)]
    public Task ReplacementRedirectsTheGraveyardRemainder() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, (name, variant) => Game.Play(name, variant, 4, restInPeace: true), output);

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, scenario) => Game.PlayCard(name, scenario), output);
}
