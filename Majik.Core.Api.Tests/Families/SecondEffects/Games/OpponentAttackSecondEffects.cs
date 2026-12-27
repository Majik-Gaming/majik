using Majik.Core.Definitions;
using static Majik.Core.Api.Tests.Families.MangaraInAGameTests;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class OpponentAttackSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;" + OpponentAttackThresholdInAGameTests.Head
        + "^ " + OpponentAttackThresholdInAGameTests.If + "^ draw a card.)";
    private const string Method = nameof(MangaraInAGameTests.TheAttackLineResolvesBesideAResponse);

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("triggered", "subject/declaration", "opponent", ReadTime.Event),
            Name, Citation, "ability[0].When", new TriggerDef.PlayerAttacks { ByOpponent = true },
            typeof(MangaraInAGameTests), Method, [2, "redirect", 1], ["Misleading Signpost", "Karn, the Great Creator"]),
        .. from time in new[] { ReadTime.Event, ReadTime.Resolve }
           from property in new[] { "Controller", "object identity" }
           let role = property == "Controller" ? "defenders" : "attackers"
           select new SecondEffectGame(new("triggered", "operand/intervening/" + role, property, time),
                Name, Citation, "ability[0].If", new ConditionDef.DeclaredAttackersAgainstYou(2),
                typeof(MangaraInAGameTests), Method, property == "Controller" ? [2, "redirect", 1] : [2, "remove", 0],
                property == "Controller" ? ["Misleading Signpost", "Karn, the Great Creator"] : ["Murder"]),
    ];
}
