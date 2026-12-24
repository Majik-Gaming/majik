using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>The bots do not destroy or exile their own permanents, or pay for a removal that removes nothing, with an
/// activated ability (CR 602.2b, 702.12b), while the offer a person gets stays as the rules have it (CR 602.2).</summary>
public sealed class TargetedRemovalActivationIsJudgedTests
{
    private static Permanent Put(TestGame game, Player player, string name, bool tapped = false)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        if (tapped) permanent.Tap();
        return permanent;
    }

    private static ActivatedAbility Removal(Permanent source) => source.Abilities.OfType<ActivatedAbility>()
        .Single(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.Destroy or EffectDef.Exile });

    private static bool Searches(TestGame game, Permanent source) =>
        LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice).OfType<PriorityAction.ActivateAbility>()
            .Any(action => ReferenceEquals(action.Ability, Removal(source)));

    private static async Task<bool> EngineBotActivates(TestGame game, Permanent source) =>
        await new HeuristicBotAgent().ChoosePriorityActionAsync(game.Context(game.Alice), default)
            is PriorityAction.ActivateAbility chosen && ReferenceEquals(chosen.Ability, Removal(source));

    private static async Task Judged(TestGame game, Permanent source, bool activates, string why)
    {
        Searches(game, source).Should().Be(activates, why);
        (await EngineBotActivates(game, source)).Should().Be(activates, why);
    }

    /// <summary>Its own permanent is a legal target and the opponent's is not one, until the opponent has one.</summary>
    [Theory]
    [InlineData("Royal Assassin", "Grizzly Bears", true, "Hill Giant", "")]
    [InlineData("Visara the Dreadful", "Grizzly Bears", false, "Hill Giant", "")]
    [InlineData("Kami of Ancient Law", "Glorious Anthem", false, "Glorious Anthem", "")]
    [InlineData("Lightbringer", "Walking Corpse", false, "Walking Corpse", "")]
    [InlineData("Strip Mine", "Forest", false, "Forest", "")]
    [InlineData("Barbarian Riftcutter", "Forest", false, "Forest", "R")]
    [InlineData("Devout Witness", "Mind Stone", false, "Mind Stone", "1W")]
    public async Task WithOnlyItsOwnToRemove_ItIsLeftAlone(string name, string own, bool tapped, string theirs, string mana)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = Put(game, game.Alice, name);
        Put(game, game.Alice, own, tapped);
        game.Place(game.Alice, "Darksteel Colossus", Majik.Core.Zones.ZoneType.Hand);
        if (mana.Length > 0) game.AddMana(game.Alice, mana);

        await Judged(game, source, false, "only its own permanent could be removed");

        Put(game, game.Bob, theirs, tapped);

        await Judged(game, source, true, "the opponent has one");
    }

    /// <summary>Rats of Rath can only ever take its controller's own (CR 115.1).</summary>
    [Fact]
    public async Task AnAbilityThatOnlyTakesItsOwn_IsLeftAlone()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var rats = Put(game, game.Alice, "Rats of Rath");
        Put(game, game.Alice, "Forest");
        Put(game, game.Bob, "Hill Giant");
        game.AddMana(game.Alice, "B");

        await Judged(game, rats, false, "it would destroy the bot's own permanent");
    }

    /// <summary>CR 702.12b: what is indestructible is not destroyed; exile takes it.</summary>
    [Theory]
    [InlineData("Visara the Dreadful", "Darksteel Myr", false)]
    [InlineData("Undead Slayer", "Walking Corpse", true)]
    public async Task WhatDestroyingDoesNotRemove_IsNoReasonToPay(string name, string theirs, bool activates)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = Put(game, game.Alice, name);
        Put(game, game.Bob, theirs);
        if (name == "Undead Slayer") game.AddMana(game.Alice, "W");

        await Judged(game, source, activates, theirs);
    }

    /// <summary>CR 602.2: the engine offers a person the activation whatever the bot thinks of it.</summary>
    [Fact]
    public async Task APersonMayStillRemoveTheirOwn()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var rats = Put(game, game.Alice, "Rats of Rath");
        var forest = Put(game, game.Alice, "Forest");
        game.AddMana(game.Alice, "B");

        (await game.ActivateAsync(game.Alice, Removal(rats), forest)).Should().BeTrue();
    }
}
