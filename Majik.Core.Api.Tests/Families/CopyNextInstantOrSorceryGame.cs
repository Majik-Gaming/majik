using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CopyNextInstantOrSorceryGame : BoardSpellGame
{
    internal const string Partition = "copy-next-instant-or-sorcery";
    internal const string Instruction = "when you next cast an instant or sorcery spell this turn, copy that spell. You may choose new targets for the copy";

    internal override string Row => Partition;
    internal override string Words => Instruction;
    internal override IEnumerable<string> OtherWords =>
    [
        Instruction.Replace("next cast", "cast", StringComparison.Ordinal),
        Instruction.Replace("this turn", "next turn", StringComparison.Ordinal),
        Instruction.Replace("copy that spell", "copy that spell twice", StringComparison.Ordinal),
        Instruction.Replace("may choose", "choose", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var copies = game.Record<SpellCopiedEvent>();
        return new Board(
            () => string.Join("/", copies.Select(e => e.Spell.Controller.Id)),
            string.Join("/", casters.Select(caster => caster.Id)))
        {
            Then = async () =>
            {
                copies.Clear();
                foreach (var caster in casters)
                {
                    await ScenarioKit.Cast(game, caster, "Shock", "R", foe);
                    game.Script(caster).QueueTargets([]);
                    await game.ResolveAsync();
                }
            },
        };
    }
}

[Trait("Category", "Guard")]
public sealed class CopyNextInstantOrSorceryProofTests
{
    private const string F = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = CopyNextInstantOrSorceryGame.Partition;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Row)]
    public Task ControlChange() => Game.PlayCard("Doublecast", Variant.ControlChange);

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats() => Game.PlayCard("Doublecast", Variant.ThreeSeats);

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Row)]
    public Task Copy() => Game.PlayCard("Doublecast", Variant.Copy);

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Row)]
    public Task Countered() => Game.CounteredThenCastAgain("Doublecast", Variant.Plain);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Row)]
    public Task GraveyardReplacement() => Game.Play("Doublecast", Variant.Plain, 2, restInPeace: true);
}
