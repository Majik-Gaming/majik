using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CountedDamageSpellGame : BoardSpellGame
{
    internal const string Partition = "damage";
    internal const string Name = "Instruction Fixture";
    internal const string Example = Name + " deals damage to target creature equal to the number of Mountains you control";

    internal override string Row => Partition;
    internal override string Words => Example;
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords =>
    [
        Name + " deals damage to target creature equal to Mountains you control",
        Name + " deals damage equal to the number of Mountains you control to target creature, then draw a card",
        Name + " deals X damage to target creature and you gain X life",
    ];

    // Converge counts the colors really spent (CR 106.1, 601.2h), so the fixture pays with three.
    private protected override string FixtureMana(string words) =>
        words.Contains(CountedBoostWords.ColorsSpent, StringComparison.Ordinal) ? "WUB" : base.FixtureMana(words);

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        Arrange(game, casters, foe, words, FixtureMana(words).Count(pip => "WUBRG".Contains(pip)));

    private protected override Board ArrangePrinted(TestGame game, IReadOnlyList<Player> casters, Player foe,
        CardData.CardEntity card, string words) =>
        Arrange(game, casters, foe, words, "WUBRG".Count(pip => (card.ManaCost ?? "").Contains(pip)));

    private Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words, int colors)
    {
        var read = CountDamageWords.Read(words);
        // "For each Aura attached to that creature" is counted on each recipient, not once.
        if (SentenceDamageWords.Read(words) is { } sentence && (sentence.PerAura || read is null))
            return sentence.Arrange(game, casters, foe, FixtureX);
        var printed = read ?? throw new InvalidOperationException($"No damage game for '{words}'.");
        printed.Count.Arrange(game);
        printed.ArrangeGroup(game, casters[0]);
        // A planeswalker remains legal for a copy controlled by the original opponent (CR 707.10c).
        var target = printed.Recipient == "target opponent or planeswalker" ? game.Place(foe, "Chandra Nalaar")
            : printed.Aims ? printed.Target(game, casters[0], foe) : null;
        var hits = game.Record<DamageDealtEvent>();
        var life = casters.Distinct().ToDictionary(seat => seat, seat => seat.LifeTotal);
        var recipients = casters.Select(seat => printed.Recipients(game, seat, target).ToArray()).ToArray();
        var paidPower = printed.Count.Noun is "the sacrificed creature's power" or CountedBoostWords.ExiledPower;

        string Expected()
        {
            var expected = casters.Select((seat, i) =>
            {
                // The copier is in its controller's graveyard by the time the copy resolves (CR 608.2n).
                var copier = i == 1 && printed.Count.Noun == "instant and sorcery cards in your graveyard" ? 1 : 0;
                // CR 707.10: a copy had no mana spent on it.
                var amount = printed.Count.Noun == CountedBoostWords.ColorsSpent ? i == 0 ? colors : 0
                    : printed.Amount(game, seat) + copier;
                return (Seat: seat, Amount: amount);
            }).ToArray();
            // CR 120.8: no damage is no event.
            var dealt = expected.SelectMany((entry, i) => recipients[i].Where(_ => entry.Amount > 0)
                .Select(recipient => CountDamageWords.Receipt(recipient, entry.Amount)));
            return Summarize(dealt, life.Keys.Select(seat => printed.Gain ? expected.Where(x => x.Seat == seat).Sum(x => x.Amount) : 0));
        }
        return new Board(
            () => Summarize(hits.Select(CountDamageWords.FromPacket), life.Select(seat =>
                seat.Key.LifeTotal - seat.Value + hits.Where(hit => hit.TargetPlayer == seat.Key).Sum(hit => hit.Amount))),
            paidPower ? "" : Expected())
        {
            ExpectedAfterPayment = paidPower ? Expected : null,
            Chosen = target is null ? [] : [target],
        };

        static string Summarize(IEnumerable<string> events, IEnumerable<int> gained) =>
            string.Join(", ", events.Order(StringComparer.Ordinal)) + " / " + string.Join(", ", gained);
    }
}

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class CountedDamageSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = CountedDamageSpellGame.Partition;

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Partition};{CountedDamageSpellGame.Example}", CountedDamageSpellGame.Name));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task FromAnotherPlayersExile() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task AtThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task CopyRecounts() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public Task CounteredThenCastAgain() =>
        new InstructionSpellProof().Sweep(Partition, Variant.Plain, new CountedDamageSpellGame().CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public Task ExiledAsItResolves() => new InstructionSpellProof().Sweep(Partition, Variant.Plain,
        (name, variant) => new CountedDamageSpellGame().Play(name, variant, 2, restInPeace: true), output);

    private Task Sweep(Variant variant) => new InstructionSpellProof().Sweep(Partition, variant,
        (name, scenario) => new CountedDamageSpellGame().PlayCard(name, scenario), output);
}
