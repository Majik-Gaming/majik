using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ChangeColorsSpellGame : BoardSpellGame
{
    internal override string Row => "change-colors";
    internal override string Words => "target creature becomes the color of your choice until end of turn";
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords =>
        ["target creature becomes blue until end of turn", "target creature becomes colorless until end of turn",
            "target creature becomes purple until end of turn", "target creature becomes red next turn"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var color = ColorChangeWitness.Read(words)!;
        var first = Put(game, foe, color.ChosenColors.Contains(ManaColor.Green) ? "Silvercoat Lion" : "Grizzly Bears");
        var second = Put(game, casters[0], "Hill Giant");
        var witness = Put(game, foe, "Elite Vanguard");
        if (words.Contains("untap that creature", StringComparison.OrdinalIgnoreCase)) ((Majik.Core.Cards.Permanent)first).Tap();
        var spell = color.TargetsOnlySpell ? ColorChangeWitness.PutSpell(game, foe) : null;
        object[] legal = color.TargetsOnlySpell ? [spell!]
            : color.TargetsSpell ? [first, second, witness, Put(game, foe, "Forest")]
            : [first, second, witness];
        object[] chosen = spell is not null ? [spell] : color.TargetsSeveral ? [first, second] : [first];
        var observations = legal.Select(target => (target, Watch: color.Watch(target))).ToArray();
        foreach (var caster in casters) color.Queue(game, caster);
        return new(
            () => string.Join(";", observations.Select(item => item.Watch.Seen())),
            string.Join(";", observations.Select(item => item.Watch.Expected(chosen.Contains(item.target) ? casters.Count : 0))))
        {
            Chosen = chosen,
            Named = legal,
        };
    }
}
