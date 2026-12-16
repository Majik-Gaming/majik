using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

public sealed class CombatRestrictionTargetTests
{
    // CR 602.2b. Both players have legal targets. Let the desktop bot answer
    // the real target prompt, then inspect the effect of the chosen activation.
    [Theory]
    [InlineData("Rogue's Passage", "CCCC", CombatRestriction.CannotBeBlocked)]
    [InlineData("Escape Tunnel", "", CombatRestriction.CannotBeBlocked)]
    [InlineData("Crafty Pathmage", "", CombatRestriction.CannotBeBlocked)]
    [InlineData("Sandstorm Verge", "CCC", CombatRestriction.CannotBlock)]
    [InlineData("Hall Monitor", "RC", CombatRestriction.CannotBlock)]
    [InlineData("Thundersong Trumpeter", "", CombatRestriction.CannotAttack)]
    public async Task EvasionHelpsOurCreatureAndProhibitionsHinderTheirs(
        string name, string mana, CombatRestriction restriction)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        var ours = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), a => a.TargetRequests.Count > 0);
        game.AddMana(game.Alice, mana);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "LivingEnd", 6234));

        Assert.True(await game.ActivateAsync(game.Alice, ability));
        game.SetAgent(game.Alice, game.Script(game.Alice));
        await game.ResolveAsync();

        var helps = restriction == CombatRestriction.CannotBeBlocked;
        Assert.Equal(helps, game.Services.Effects.HasRestriction(ours, restriction));
        Assert.Equal(!helps, game.Services.Effects.HasRestriction(theirs, restriction));
    }
}
