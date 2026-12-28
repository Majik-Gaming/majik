using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class WatchedEntersOrAttacksSecondEffects : ISecondEffectGames
{
    private static readonly string Citation = $"family:triggered(watched-event;{WatchedEntersOrAttacksEventGame.Head}^ "
        + CounterThenRevealFirstLandInstructionGame.Example.Replace(',', '^') + ".)";

    public IEnumerable<SecondEffectGame> Games => [Game("Controller"), Game("commander designation")];

    private static SecondEffectGame Game(string property) =>
        new(new("triggered", "subject/per object", property, ReadTime.Event),
            "Janice Rand, Essential Aide", Citation, "ability[0].When",
            new TriggerDef.WatchedEntersOrAttacks(TriggerPlayer.You, new ObjectFilter.IsCommander()),
            typeof(WatchedEntryOrAttackInAGameTests), nameof(WatchedEntryOrAttackInAGameTests.AStolenCommanderQualifiesAndAKnownCopyDoesNot),
            [4], ["Isamaru, Hound of Konda", "Yargle, Glutton of Urborg"]);
}
