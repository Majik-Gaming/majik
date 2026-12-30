using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RevealedHandSpellGame : BoardSpellGame
{
    internal const string Partition = "revealed-hand";
    internal const string Discard = ". That player discards that card";
    internal const string Reveal = "target player reveals their hand. You choose ";
    internal const string SampleWords = Reveal + "a nonland card from it" + Discard + ". You lose 2 life";
    internal override string Row => Partition;
    internal override string Words => SampleWords;
    internal override bool SharesItsBoardWithMutants => true;
    internal override bool TargetsAnOpponent(string words) => words.StartsWith("target opponent", StringComparison.Ordinal);

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("from it", "from their graveyard", StringComparison.Ordinal),
        Words.Replace("that card", "another card", StringComparison.Ordinal),
        Words.Replace("You choose", "You may choose", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var (good, other, bad) = words switch
        {
            _ when words.Contains("noncreature, nonland", StringComparison.Ordinal) => ("Lightning Bolt", "Counterspell", "Grizzly Bears"),
            _ when words.Contains("with mana value 3 or less", StringComparison.Ordinal) => ("Jace Beleren", "Lightning Bolt", "Hill Giant"),
            _ when words.Contains("with mana value 4 or greater", StringComparison.Ordinal) => ("Hill Giant", "Wrath of God", "Jace Beleren"),
            _ when words.Contains("with mana value 3 or greater", StringComparison.Ordinal) => ("Hill Giant", "Wrath of God", "Grizzly Bears"),
            _ when words.Contains("instant or sorcery", StringComparison.Ordinal) => ("Lightning Bolt", "Wrath of God", "Grizzly Bears"),
            _ when words.Contains("artifact or creature", StringComparison.Ordinal) => ("Grizzly Bears", "Sol Ring", "Lightning Bolt"),
            _ when words.Contains("creature or planeswalker", StringComparison.Ordinal) => ("Grizzly Bears", "Jace Beleren", "Lightning Bolt"),
            _ when words.Contains("nonland permanent", StringComparison.Ordinal) => ("Grizzly Bears", "Sol Ring", "Lightning Bolt"),
            _ when words.Contains("a creature card", StringComparison.Ordinal) => ("Grizzly Bears", "Hill Giant", "Lightning Bolt"),
            _ when words.Contains("a card from it", StringComparison.Ordinal) => ("Island", "Grizzly Bears", null),
            _ => ("Grizzly Bears", "Lightning Bolt", "Island"),
        };
        var decline = bad is null ? null : game.Place(foe, bad, ZoneType.Hand);
        var otherCard = game.Place(foe, other, ZoneType.Hand);
        var chosen = casters.Select(caster => (caster, card: game.Place(foe, good, ZoneType.Hand))).ToArray();
        var discard = words.Contains(Discard, StringComparison.Ordinal);
        var loss = words.Contains(". You lose 2 life", StringComparison.Ordinal) ? 2 : 0;
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        var reveals = game.Record<CardRevealedEvent>();
        var discards = game.Record<DiscardedEvent>();
        var scry = words.EndsWith(". Scry 1", StringComparison.Ordinal)
            ? casters.Select(caster => (caster, top: caster.Zones.Library.GetCards().First())).ToArray() : [];
        foreach (var (caster, top) in scry) game.Script(caster).QueueScryDecision(new ScryAction.ScryDecision([top], []));

        foreach (var (caster, card) in chosen)
            game.Script(caster).QueueFromRevealed((shown, eligible) =>
            {
                Assert.Contains(otherCard, eligible);
                if (decline is not null)
                {
                    Assert.Contains(decline, shown);
                    Assert.DoesNotContain(decline, eligible);
                }
                return card;
            });

        return new Board(() => string.Join(",", chosen.Select(pick => pick.card.Zone == ZoneType.Exile
            || discard && pick.card.Zone == ZoneType.Graveyard)), string.Join(",", chosen.Select(_ => true)))
        {
            Chosen = [foe],
            Named = TargetsAnOpponent(words)
                ? [.. game.Players.Where(player => player != casters[0])] : [.. game.Players],
            Then = () =>
            {
                if (chosen.Length == 0) return Task.CompletedTask;
                Assert.Contains(reveals, reveal => reveal.Card == otherCard && reveal.From == ZoneType.Hand && reveal.Viewers is null);
                if (decline is not null) Assert.Equal(ZoneType.Hand, decline.Zone);
                Assert.Equal(ZoneType.Hand, otherCard.Zone);
                if (discard) Assert.All(chosen, pick => Assert.Contains(discards, e => e.Card == pick.card && e.Player == foe));
                else Assert.DoesNotContain(discards, e => e.Player == foe);
                Assert.All(scry, entry => Assert.Same(entry.top, entry.caster.Zones.Library.GetCards().Last()));
                Assert.All(game.Players, player =>
                    Assert.Equal(life[player] - loss * casters.Count(caster => caster == player), player.LifeTotal));
                return Task.CompletedTask;
            },
        };
    }
}

[Trait("Category", "Guard")]
public sealed class RevealedHandSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = RevealedHandSpellGame.Partition;
    private static readonly RevealedHandSpellGame Game = new();

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{RevealedHandSpellGame.SampleWords}"));

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task Countered() => new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [SecondEffectCase]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task Replacement() => new InstructionSpellProof().Sweep(Row, Variant.Plain,
        (name, variant) => Game.Play(name, variant, 4, restInPeace: true), output);

    private Task Sweep(Variant variant) => new InstructionSpellProof().Sweep(Row, variant,
        (name, layout) => Game.PlayCard(name, layout), output);
}
