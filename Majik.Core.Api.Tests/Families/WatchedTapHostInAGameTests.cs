using Majik.Bot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class WatchedTapHostInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsAimATapPenaltyAtAnOpponentsUsefulPermanent(int seats, bool desktop)
    {
        foreach (var name in new[] { "Psychic Venom", "Contaminated Ground", "Blight", "Spreading Algae",
                     "Insolence", "Lust for War", "Wild Growth" })
        {
            using var game = new TestGame(bob: new(), carol: seats == 4 ? new() : null,
                dave: seats == 4 ? new() : null, seed: 83, playersGame: true);
            var you = game.Alice;
            var basic = name == "Spreading Algae" ? "Swamp" : "Forest";
            var creatureAura = name is "Insolence" or "Lust for War";
            var own = game.Place(you, basic);
            game.Place(you, "Craw Wurm");
            foreach (var opponent in game.Players.Skip(1))
            {
                game.Place(opponent, basic);
                game.Place(opponent, "Grizzly Bears");
            }
            var productive = game.Place(game.Players[^1], "Ancient Tomb");
            var aura = (Permanent)game.Place(you, name, ZoneType.Hand);
            game.SetTurn(you);
            game.AddMana(you, "2UBBGR");
            game.SetAgent(you, desktop ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: 83,
                Strategy: "heuristic")) : new HeuristicBotAgent());

            var reversed = game.Record<CastReversedEvent>();
            await game.ResolveAsync();

            Assert.True(aura.IsPresentOnBattlefield, $"{name}: {string.Join(", ", reversed.Select(e => e.Reason))}");
            if (creatureAura || name == "Spreading Algae")
                Assert.NotSame(you, Assert.IsAssignableFrom<Permanent>(aura.AttachedTo).Controller);
            else
                Assert.Same(name == "Wild Growth" ? own : productive, aura.AttachedTo);
        }
    }

    // CR 603.2e, 608.2h, 701.26a. A real tap names the original land and uses its
    // controller at resolution. Moving the Aura does not change that referent.
    [Theory]
    [InlineData(2, "its controller loses 2 life", 2, 0, false)]
    [InlineData(4, "its controller loses 2 life", 2, 0, false)]
    [InlineData(2, "its controller mills three cards", 0, 3, false)]
    [InlineData(4, "its controller mills three cards", 0, 3, false)]
    [InlineData(2, "this Aura deals 2 damage to that land's controller", 2, 0, false)]
    [InlineData(4, "this Aura deals 2 damage to that land's controller", 2, 0, false)]
    [InlineData(2, "destroy it", 0, 0, true)]
    [InlineData(4, "destroy it", 0, 0, true)]
    public async Task ARealTapRemembersTheLandWhenTheAuraMoves(int seats, string instruction, int loss, int mill, bool destroy)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var opponent = game.Players[^1];
        var land = (Permanent)game.Place(opponent, "Forest");
        var nextHost = (Permanent)game.Place(opponent, "Island");
        for (var i = 0; i < 4; i++) game.Place(you, "Plains", ZoneType.Library);
        var builder = CardDefinition.Enchantment("Fixture Aura", "").WithSubtype(CardSubtype.Aura)
            .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(EnchantCreatureFamily.Host.Land));
        var head = destroy ? "When enchanted land becomes tapped" : "Whenever enchanted land becomes tapped";
        if (Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>($"{head}, {instruction}.",
                TriggeredLineFamily.Host("this Aura"), out _) is { } frame)
            builder.WithAbility(frame);
        var aura = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(builder.Build(), you));
        aura.AttachAura(land);
        var life = you.LifeTotal;
        var foeLife = opponent.LifeTotal;

        using (game.Game.EnterScope())
        {
            Assert.True(Fx.Tap(nextHost, opponent));
            Assert.True(Fx.Tap(land, opponent));
            Assert.False(Fx.Tap(land, opponent));
            aura.AttachAura(nextHost);
            land.ChangeController(you);
        }

        await game.ResolveAsync();

        Assert.Equal(life - loss, you.LifeTotal);
        Assert.Equal(foeLife, opponent.LifeTotal);
        Assert.Equal(4 - mill, you.Zones.Library.GetCards().Count());
        Assert.Equal(destroy ? ZoneType.Graveyard : ZoneType.Battlefield, land.Zone);
        Assert.True(nextHost.IsPresentOnBattlefield);
    }
}
