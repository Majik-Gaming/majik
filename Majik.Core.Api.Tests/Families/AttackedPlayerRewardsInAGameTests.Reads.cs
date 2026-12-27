using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackedPlayerRewardsInAGameTests
{
    [Theory]
    [InlineData("Curse of Bounty")]
    [InlineData("Curse of Verbosity")]
    [InlineData("Curse of Vitality")]
    public void OtherRepeatedActionsStillRequireTheirOwnInstruction(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        Assert.Null(DefinitionGenerator.Generate(card).Card);
    }

    [Theory]
    [InlineData(AttackedPlayerRewardsInstructionGame.Gold)]
    [InlineData(AttackedPlayerRewardsInstructionGame.Zombie)]
    public void RepetitionNeedsTheAttackedPlayerAndExactWording(string creation)
    {
        var words = creation + AttackedPlayerRewardsInstructionGame.Repeat;
        Assert.IsType<EffectDef.AttackedPlayerRewards>(TriggerProductGame.Frame(PlayerAuraInAGameTests.Head, words).Effect);
        Assert.False(TriggerProductGame.Allowed("Whenever one or more creatures attack", words));
        Assert.False(TriggerProductGame.Allowed(PlayerAuraInAGameTests.Head,
            words.Replace("Each opponent", "Each player", StringComparison.Ordinal)));
        Assert.Null(TriggerProductGame.TryFrame(PlayerAuraInAGameTests.Head, "you may " + words));
    }
}
