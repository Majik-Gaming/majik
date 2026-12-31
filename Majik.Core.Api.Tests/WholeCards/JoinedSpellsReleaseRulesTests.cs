using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class JoinedSpellsReleaseRulesTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RallyManeuverKeepsTheSurvivingTargetsOwnInstructions(int seats)
    {
        foreach (var gone in new[] { 0, 1, 2 })
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var first = (Permanent)game.Place(you, "Grizzly Bears");
            var second = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            var spell = game.Place(you, "Rally Maneuver", ZoneType.Hand);
            game.AddMana(you, "WWW");
            Assert.True(await game.CastAsync(you, spell, first, second));
            Assert.DoesNotContain(first, game.Script(you).TargetRequestsSeen[^1].LegalCandidates);

            // Rule 608.2b: the other target is still affected, by its own instructions.
            if (gone == 1) game.Leave(first, ZoneType.Exile);
            if (gone == 2) game.Leave(second, ZoneType.Exile);
            await game.ResolveAsync();
            if (gone != 1)
            {
                Assert.Equal((4, 2), (first.GetEffectivePower(), first.GetEffectiveToughness()));
                Assert.True(first.HasEffectiveKeyword("First strike"));
                Assert.False(first.HasEffectiveKeyword("Lifelink"));
            }
            if (gone != 2)
            {
                Assert.Equal((2, 4), (second.GetEffectivePower(), second.GetEffectiveToughness()));
                Assert.True(second.HasEffectiveKeyword("Lifelink"));
                Assert.False(second.HasEffectiveKeyword("First strike"));
            }
        }
    }
}
