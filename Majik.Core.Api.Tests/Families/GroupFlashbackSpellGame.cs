using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GroupFlashbackSpellGame : BoardSpellGame
{
    internal const string Partition = "group-flashback";
    internal const string Instruction = "each instant and sorcery card in your graveyard gains flashback until end of turn. The flashback cost is equal to its mana cost";
    internal override string Row => Partition;
    internal override string Words => Instruction;
    internal override IEnumerable<string> OtherWords =>
    [
        Instruction.Replace("Each", "Target", StringComparison.OrdinalIgnoreCase),
        Instruction.Replace("until end of turn", "until your next turn", StringComparison.Ordinal),
        Instruction.Replace("its mana cost", "{0}", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var spells = casters.Select(caster => (caster, card: game.Place(caster, "Revitalize", ZoneType.Graveyard))).ToArray();
        var other = game.Players.Except(casters).Select(p => game.Place(p, "Revitalize", ZoneType.Graveyard)).ToArray();
        var creature = game.Place(casters[0], "Grizzly Bears", ZoneType.Graveyard);
        foreach (var (caster, _) in spells) game.AddMana(caster, "{1}{W}");

        return new Board(
            () => string.Join("/", spells.Select(x => x.card.Zone).Concat(other.Select(card => card.Zone)).Append(creature.Zone)),
            string.Join("/", spells.Select(_ => ZoneType.Exile).Concat(other.Select(_ => ZoneType.Graveyard)).Append(ZoneType.Graveyard)))
        {
            Then = async () =>
            {
                foreach (var (caster, card) in spells)
                {
                    var offer = GroupFlashbackInAGameTests.Offers(game, caster, card).SingleOrDefault();
                    if (offer is null) continue;
                    if (!await game.ActAsync(caster, offer)) throw new InvalidOperationException("The temporary flashback was refused.");
                    await game.ResolveAsync();
                }
            },
        };
    }
}

[Trait("Category", "Guard")]
public sealed class GroupFlashbackInstructionRowProofTests
{
    private const string F = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = GroupFlashbackSpellGame.Partition;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Row)]
    public Task ControlChange() => Game.PlayCard(GroupFlashbackInAGameTests.Past, Variant.ControlChange);

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats() => Game.PlayCard(GroupFlashbackInAGameTests.Past, Variant.ThreeSeats);

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Row)]
    public Task Copy() => Game.PlayCard(GroupFlashbackInAGameTests.Past, Variant.Copy);

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Row)]
    public Task Countered() => Game.CounteredThenCastAgain(GroupFlashbackInAGameTests.Past, Variant.Plain);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Row)]
    public Task GraveyardReplacement() => Game.Play(GroupFlashbackInAGameTests.Past, Variant.Plain, 2, restInPeace: true);
}
