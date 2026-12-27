using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class DemonstrateSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("spell-instruction", "target", "zone identity", ReadTime.Resolve),
            DemonstrateInAGameTests.Technique, "family:spell-instruction(token-copy;create a token that's a copy of target permanent you control)",
            "spell.Targets[0]", TargetPhraseFamily.Describe(new TargetSpec(Selector.Permanents(ObjectFilter.Any & ObjectFilter.YouControl), 1, 1, new TargetRules())),
            typeof(DemonstrateInAGameTests),
            nameof(DemonstrateInAGameTests.AfterAnOpponentsRetargetIsBlinkedOnlyTheCastersCopyAndOriginalResolve),
            [], ["Grizzly Bears", "Hill Giant", "Ornithopter", "Flicker of Fate"]),
    ];
}
