using System.Globalization;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using PrintedCohort = Majik.Core.Api.Tests.Families.FixedCreatureTokenSpellInAGameTests.PrintedCohort;

namespace Majik.Core.Api.Tests.Families;

internal sealed class VariableTokenBatchSpellGame : BoardSpellGame
{
    internal override string Row => VariableTokenBatchSpellRow.Partition;
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words => "create X tapped 1/1 blue and red Elemental Wizard creature tokens with flying";
    internal override IEnumerable<string> OtherWords =>
    [
        "create zero 1/1 red Elemental creature tokens",
        "create X 1/1 red Elemental creature token",
        "create X 2/1 blue and red Elemental Wizard creature tokens with flying",
        "create X tapped Treasure tokens",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var where = words.IndexOf(", where X is ", StringComparison.Ordinal);
        var counted = where < 0 ? null
            : CountedWords.Of("draw cards equal to " + words[(where + ", where X is ".Length)..]);
        if (where >= 0 && counted is null) throw new ArgumentException("The game needs a board for " + words);
        counted?.Arrange(game);

        var body = words["create X ".Length..(where < 0 ? words.Length : where)];
        var tapped = body.StartsWith("tapped ", StringComparison.Ordinal);
        if (tapped) body = body["tapped ".Length..];
        var after = body.IndexOf(". Exile ", StringComparison.Ordinal);
        var exiles = after >= 0;
        if (exiles) body = body[..after];
        var creature = body.Contains(" creature tokens", StringComparison.Ordinal);
        var replacement = body.Replace("X/X", $"{X}/{X}", StringComparison.Ordinal);
        var quoted = creature ? QuotedTokenEvidence.Read("create three " + replacement) : null;
        var printed = creature && quoted is null ? PrintedCohort.Read("Create three " + replacement + ".") : null;
        var before = Tokens(game).ToHashSet();
        var countsNewCreatures = words.EndsWith("the number of creatures on the battlefield", StringComparison.Ordinal);
        var expected = new List<(Player Caster, int Count)>();
        var total = 0;
        foreach (var caster in casters.Reverse())
        {
            var count = (counted?.Count(game, caster) ?? X) + (countsNewCreatures && creature ? total : 0);
            expected.Add((caster, count));
            total += count;
        }
        var seen = 0;
        return new(() => seen.ToString(CultureInfo.InvariantCulture), total.ToString(CultureInfo.InvariantCulture))
        {
            Then = async () =>
            {
                var tokens = Tokens(game).Where(card => !before.Contains(card)).ToArray();
                seen = tokens.Length;
                foreach (var group in expected.GroupBy(batch => batch.Caster))
                {
                    var owned = tokens.Where(card => ReferenceEquals(card.Owner, group.Key)).ToArray();
                    var count = group.Sum(batch => batch.Count);
                    if (quoted is not null) quoted.Check(group.Key, owned, count);
                    else if (printed is not null) printed.Compare(group.Key, owned, count);
                    else
                    {
                        Assert.Equal(count, owned.Length);
                        Assert.All(owned, token => Assert.StartsWith(body[..^" tokens".Length], token.Name, StringComparison.Ordinal));
                    }
                    Assert.All(owned, token => Assert.Equal(tapped, token.IsTapped));
                    if (printed is { Extra: CardType.Land } && printed.Subtypes.Contains(CardSubtype.Forest))
                        foreach (var token in owned)
                        {
                            var mana = Assert.Single(EffectiveManaAbilities.For(token, game.Services.Effects));
                            Assert.Equal(1, mana.ManaGenerated.Green);
                            Assert.True(token.HasSummoningSickness);
                            Assert.False(mana.CanActivate());
                        }
                }
                if (!exiles) return;
                await game.BeginStepAsync(Majik.Core.StateMachine.StepStateType.End);
                Assert.All(tokens, token => Assert.False(token.IsPresentOnBattlefield));
            },
        };
    }

    private static IEnumerable<Permanent> Tokens(TestGame game) =>
        game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).OfType<Permanent>().Where(card => card.IsToken);
}

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class VariableTokenBatchSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = VariableTokenBatchSpellRow.Partition;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);
    private static LineReading Reading => new(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}");

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(Reading);

    [Fact]
    public async Task AChangedTokenBatchCannotPassTheOriginalGame()
    {
        var family = FamilyRegistry.Audited.Single(candidate => candidate.Id == Family);
        Assert.NotEmpty(family.Proof!.Mutations(Reading));
        Assert.Empty(await FamilyAudit.Survivors(family, [Reading]));
    }

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task Countered() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task Replacement() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, (name, variant) =>
            Game.Play(name, variant, 2, restInPeace: true), output);

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, play) => Game.PlayCard(name, play), output);
}
