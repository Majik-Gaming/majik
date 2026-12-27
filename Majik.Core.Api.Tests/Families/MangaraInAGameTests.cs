using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MangaraInAGameTests
{
    internal const string Name = "Mangara, the Diplomat";

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task TheWholeCardPlaysBesideDredge(int seats, bool replaceAttackDraw)
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(seats);
        var you = game.Bob;
        game.SetTurn(you, StepStateType.PreCombatMain);
        var source = Assert.IsAssignableFrom<Permanent>(await Cast(game, you, Name));
        await game.ResolveAsync();
        Assert.Null(CardImplementation.RefusalOf(Name));
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(2, source.GetEffectivePower());
        Assert.Equal(4, source.GetEffectiveToughness());
        Assert.True(source.HasEffectiveKeyword("Lifelink"));

        // CR 601.2i, 707.10: casts belong to their own caster, from any zone. A counter and a stack copy
        // do not erase or add a cast. Both opponents get to their second spell during Alice's turn.
        var draws = game.Record<CardDrawnEvent>();
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        var first = await Cast(game, game.Alice, "Dark Ritual");
        var spell = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Alice);
        await Cast(game, you, "Counterspell", spell);
        if (seats == 4) await Cast(game, game.Carol, "Dark Ritual");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.DoesNotContain(draws, draw => draw.Player == you);

        var imp = game.Place(you, "Stinkweed Imp", ZoneType.Graveyard);
        game.Script(you).QueueYesNo(!replaceAttackDraw);
        var flashback = game.Place(game.Alice, "Think Twice", ZoneType.Graveyard);
        game.AddMana(game.Alice, "2U");
        FlashbackAlternativeCost cost;
        using (game.Game.EnterScope())
            cost = Assert.IsType<FlashbackAlternativeCost>(CastOptions.Candidates(game.Alice, game.Context(game.Alice))
                .Single(option => option.Card == flashback && option.Alternative is FlashbackAlternativeCost).Alternative);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(flashback, [], AlternativeCost: cost)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, flashback.Zone);
        Assert.Equal(replaceAttackDraw ? 1 : 0, draws.Count(draw => draw.Player == you));

        if (seats == 4)
        {
            if (replaceAttackDraw) game.Script(you).QueueYesNo(false);
            await Cast(game, game.Carol, "Dark Ritual");
            await game.ResolveAsync();
            Assert.Equal(replaceAttackDraw ? 2 : 1, draws.Count(draw => draw.Player == you));
        }

        var walker = (Permanent)game.Place(you, "Karn, the Great Creator");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        if (replaceAttackDraw) game.Script(you).QueueYesNo(true);
        await DefendingPlayerDamageInAGameTests.Attack(game, game.Alice,
            (OpponentAttackThresholdInAGameTests.Creature(game), you),
            (OpponentAttackThresholdInAGameTests.Creature(game), walker));
        Assert.Equal(seats == 4 ? 2 : 1, draws.Count(draw => draw.Player == you));
        Assert.Equal(ZoneType.Hand, imp.Zone);
        Assert.Equal(5, you.Zones.Graveyard.GetCards().Count(card => card.Name == "Island"));

        // CR 702.15b: the same permanent that supplied both abilities deals combat damage with lifelink.
        var life = you.LifeTotal;
        source.ClearSummoningSickness();
        game.SetTurn(you, StepStateType.BeginningOfCombat);
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Alice)]));
        await game.RunTurnAsync(you);
        Assert.Equal(life + 2, you.LifeTotal);
    }

    [Theory]
    [InlineData(2, "remove", 0)]
    [InlineData(4, "remove", 0)]
    [InlineData(2, "redirect", 1)]
    [InlineData(4, "redirect", 1)]
    [InlineData(2, "steal", 1)]
    [InlineData(4, "steal", 1)]
    [InlineData(2, "copy", 2)]
    [InlineData(4, "copy", 2)]
    [SecondEffectCase]
    public async Task TheAttackLineResolvesBesideAResponse(int seats, string response, int expectedDraws)
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(seats);
        var source = (Permanent)game.Place(game.Bob, Name);
        var second = OpponentAttackThresholdInAGameTests.Creature(game);
        var walker = (Permanent)game.Place(game.Bob, "Karn, the Great Creator");
        var draws = game.Record<CardDrawnEvent>();
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice,
            (OpponentAttackThresholdInAGameTests.Creature(game), game.Bob), (second, game.Bob));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
        switch (response)
        {
            case "remove":
                await Cast(game, game.Bob, "Murder", second);
                break;
            case "redirect":
                game.Script(game.Bob).QueueTargets([second]);
                game.Script(game.Bob).QueueChoice(_ => [walker]);
                await Cast(game, game.Bob, "Misleading Signpost");
                break;
            case "steal":
                game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
                break;
            case "copy":
                using (game.Game.EnterScope())
                    OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Bob, game.Services.EventBus);
                break;
        }
        await game.ResolveAsync();

        Assert.Equal(expectedDraws, draws.Count);
        Assert.All(draws, draw => Assert.Equal(game.Bob, draw.Player));
        if (response == "remove") Assert.Equal(ZoneType.Graveyard, second.Zone);
        if (response == "redirect") Assert.Equal(walker.Ref, game.Game.Combat!.AttackOf(second)!.Target.Permanent);
        if (response == "steal") Assert.Same(game.Alice, source.Controller);
    }

    [Fact]
    public async Task TheAttackerCanConcedeDuringTheRedirectChoice()
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(4);
        game.Place(game.Bob, Name);
        var walker = (Permanent)game.Place(game.Bob, "Karn, the Great Creator");
        var attacker = OpponentAttackThresholdInAGameTests.Creature(game);
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice,
            (attacker, game.Bob), (OpponentAttackThresholdInAGameTests.Creature(game), game.Bob));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        Task? departure = null;
        game.Script(game.Bob).QueueTargets([attacker]);
        game.Script(game.Bob).QueueChoice(_ =>
        {
            departure = game.Game.ConcedeWhenNextChecked(game.Alice);
            return [walker];
        });
        await Cast(game, game.Bob, "Misleading Signpost");
        await game.ResolveAsync();

        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(game.Alice.HasLost);
        Assert.Equal(0, game.Bob.Zones.Hand.Count);
    }

    internal static async Task<Card> Cast(TestGame game, Player caster, string name, params object[] targets)
    {
        var card = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, card.ManaCost);
        Assert.True(await game.CastAsync(caster, card, targets), name);
        return card;
    }
}
