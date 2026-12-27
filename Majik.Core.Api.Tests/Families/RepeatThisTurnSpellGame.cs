using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RepeatThisTurnSpellGame : BoardSpellGame
{
    internal const string Partition = "repeat-this-turn";
    internal const string Instruction = "whenever you cast a creature spell this turn, draw a card";
    internal const string Card = "Glimpse of Nature";

    internal override string Row => Partition;
    internal override string Words => Instruction;
    internal override IEnumerable<string> OtherWords =>
    [
        "whenever you cast a creature spell next turn, draw a card",
        "when you cast a creature spell this turn, draw a card",
        "whenever you cast a creature spell this turn, draw a card and discard a card",
    ];

    private static Board ArrangeCombat(TestGame game, IReadOnlyList<Player> casters)
    {
        var defender = casters.Last();
        var attacker = game.Players.First(seat => seat != defender);
        var first = CombatDamageHits.Attacker(game, attacker, "");
        var second = CombatDamageHits.Attacker(game, attacker, "");
        var tokens = 2 * casters.Count(seat => seat == defender);
        return new Board(
            () => $"{first.Zone != ZoneType.Battlefield},{second.Zone != ZoneType.Battlefield};"
                + string.Join(",", casters.Distinct().Select(seat =>
                    seat.Zones.Battlefield.GetCards().OfType<Permanent>().Count(card => card.IsToken))),
            $"True,True;{string.Join(",", casters.Distinct().Select(seat => seat == defender ? tokens : 0))}")
        {
            Then = () => CombatDamageHits.Attack(game, attacker, [first, second], 2, () => _ => { }, defender),
        };
    }

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        if (words.StartsWith("until end of turn, whenever a creature deals combat damage to you, ", StringComparison.Ordinal))
            return ArrangeCombat(game, casters);
        var libraryCounts = casters.Select(caster => caster.Zones.Library.Count).ToArray();
        return new Board(
            () => string.Join(",", casters.Select((caster, i) => libraryCounts[i] - caster.Zones.Library.Count)),
            string.Join(",", casters.Select(caster => 2 * casters.Count(seat => seat == caster))))
        {
            Then = async () =>
            {
                // A copied registration belongs to its caster, who can cast a flash creature
                // even while another player has the turn.
                foreach (var caster in casters.Distinct())
                {
                    await ScenarioKit.Cast(game, caster, "Spectral Sailor", "U");
                    await game.ResolveAsync();
                    await ScenarioKit.Cast(game, caster, "Spectral Sailor", "U");
                    await game.ResolveAsync();
                }
            },
        };
    }
}

[Trait("Category", "Guard")]
public sealed class RepeatThisTurnSpellProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = RepeatThisTurnSpellGame.Partition;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task ControlChange() => Game.PlayCard(RepeatThisTurnSpellGame.Card, Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats() => Game.PlayCard(RepeatThisTurnSpellGame.Card, Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task Copy() => Game.PlayCard(RepeatThisTurnSpellGame.Card, Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task Countered() => Game.CounteredThenCastAgain(RepeatThisTurnSpellGame.Card, Variant.Plain);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task GraveyardReplacement() => Game.Play(RepeatThisTurnSpellGame.Card, Variant.Plain, 2, restInPeace: true);
}
