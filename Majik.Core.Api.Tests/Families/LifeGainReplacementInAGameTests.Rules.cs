using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeGainReplacementInAGameTests
{
    [Theory]
    [InlineData(LifeGainChange.Add, 1, 0, 8)]
    [InlineData(LifeGainChange.Add, 1, 1, 7)]
    [InlineData(LifeGainChange.LoseInstead, 0, 0, -3)]
    [InlineData(LifeGainChange.LoseInstead, 0, 1, -6)]
    public void OnlyTheAffectedSeatChoosesTheOrder(LifeGainChange change, int number, int choice, int delta)
    {
        using var seats = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var player = game.Alice;
        AddRule(game, new LifeGainReplacementDef(TriggerPlayer.You, LifeGainChange.Multiply, 2));
        AddRule(game, new LifeGainReplacementDef(TriggerPlayer.APlayer, change, number));
        var life = player.LifeTotal;
        var changes = game.Record<LifeChangedEvent>();
        var asked = 0;
        game.Services.Replacements.OrderChooser = (who, options) =>
        {
            Assert.Same(player, who);
            Assert.Equal(2, options.Count);
            asked++;
            return choice;
        };

        player.GainLife(3);

        Assert.Equal(life + delta, player.LifeTotal);
        Assert.Equal(1, asked);
        Assert.Equal(delta, Assert.Single(changes).NewLife - life);
    }

    [Theory]
    [InlineData(false, -3, 1)]
    [InlineData(true, 0, 0)]
    public void AProhibitionStopsTheGainBeforeEitherReplacement(bool prohibition, int delta, int prompts)
    {
        using var game = new TestGame();
        AddRule(game, new LifeGainReplacementDef(TriggerPlayer.APlayer, LifeGainChange.GainNone));
        AddRule(game, new LifeGainReplacementDef(TriggerPlayer.APlayer, LifeGainChange.LoseInstead));
        if (prohibition) AddRule(game, new CantGainLifeDef());
        var life = game.Alice.LifeTotal;
        var asked = 0;
        game.Services.Replacements.OrderChooser = (_, _) => { asked++; return 1; };

        Assert.Equal(!prohibition, Majik.Core.Rules.LifePayment.CanGain(game.Alice, 3));
        game.Alice.GainLife(0);
        game.Alice.GainLife(3);

        Assert.Equal(life + delta, game.Alice.LifeTotal);
        Assert.Equal(prompts, asked);
    }

    [Fact]
    public void TheLifeLimitAndControllerAreReadAgainForEachGain()
    {
        using var game = new TestGame();
        var source = AddRule(game, new LifeGainReplacementDef(TriggerPlayer.You, LifeGainChange.Multiply, 2, WhileLifeAtMost: 5));
        game.Alice.LoseLife(game.Alice.LifeTotal - 5);
        game.Bob.LoseLife(game.Bob.LifeTotal - 4);
        game.Alice.GainLife(1);
        Assert.Equal(7, game.Alice.LifeTotal);

        source.ChangeController(game.Bob);
        game.Alice.GainLife(1);
        game.Bob.GainLife(3);
        Assert.Equal(8, game.Alice.LifeTotal);
        Assert.Equal(10, game.Bob.LifeTotal);

        game.Leave(source, ZoneType.Exile);
        game.Bob.LoseLife(5);
        game.Bob.GainLife(2);
        Assert.Equal(7, game.Bob.LifeTotal);
    }

    [Fact]
    public void ASettingOrExchangeUsesTheGainRatherThanWritingTheTotal()
    {
        using var game = new TestGame();
        var first = game.Alice;
        var second = game.Bob;
        first.LoseLife(first.LifeTotal - 3);
        Fx.MakeLifeTotal(second, 25);
        AddRule(game, new LifeGainReplacementDef(TriggerPlayer.You, LifeGainChange.Multiply, 2));

        Fx.MakeLifeTotal(first, 10);
        Assert.Equal(17, first.LifeTotal);
        Fx.ExchangeLifeTotals(first, second);
        Assert.Equal(33, first.LifeTotal);
        Assert.Equal(17, second.LifeTotal);

        AddRule(game, new CantGainLifeDef());
        Fx.ExchangeLifeTotals(first, second);
        Assert.Equal(33, first.LifeTotal);
        Assert.Equal(17, second.LifeTotal);
    }

    [Fact]
    public void ACopyPhasesAndBlinksIndependentlyOfTheOriginal()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var original = (Permanent)game.Place(alice, "Boon Reflection");
        var copy = (Permanent)game.Place(alice, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        var life = alice.LifeTotal;

        alice.GainLife(1);
        PhaseGroups.Apply([original], []);
        alice.GainLife(1);
        PhaseGroups.Apply([], [original]);
        game.Leave(original, ZoneType.Exile);
        game.Enter(alice, original);
        alice.GainLife(1);

        Assert.Equal(life + 4 + 2 + 4, alice.LifeTotal);
    }

    [Fact]
    public void APlayerWhoConcedesAtTheChoiceReceivesNoLifeEvent()
    {
        using var seats = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        AddRule(game, new LifeGainReplacementDef(TriggerPlayer.You, LifeGainChange.Multiply, 2));
        AddRule(game, new LifeGainReplacementDef(TriggerPlayer.You, LifeGainChange.Add, 1));
        var alice = game.Alice;
        var life = alice.LifeTotal;
        var events = game.Record<LifeChangedEvent>();
        var asked = 0;
        game.Services.Replacements.OrderChooser = (_, _) =>
        {
            asked++;
            game.Game.Leave(alice, LeaveReason.Conceded);
            return 0;
        };

        alice.GainLife(3);
        alice.GainLife(3);

        Assert.Equal(1, asked);
        Assert.Equal(life, alice.LifeTotal);
        Assert.Empty(events);
    }

    [Fact]
    public void AReplacementLossStillObeysACantLoseLifeEffect()
    {
        using var game = new TestGame();
        AddRule(game, new LifeGainReplacementDef(TriggerPlayer.APlayer, LifeGainChange.LoseInstead));
        game.Services.Replacements.Register<LifeLossIntent>(
            new LambdaReplacement<LifeLossIntent>((_, _) => true, (_, _) => null, prohibition: true));
        var life = game.Alice.LifeTotal;
        var changes = game.Record<LifeChangedEvent>();

        game.Alice.GainLife(3);

        Assert.Equal(0, game.Alice.PreviewLifeGain(3));
        Assert.Equal(life, game.Alice.LifeTotal);
        Assert.Empty(changes);
    }

    [Fact]
    public void AnEnchantedPlayerProhibitionFollowsTheAttachment()
    {
        using var game = new TestGame(carol: new());
        var aura = (Permanent)AddRule(game, new CantGainLifeDef(EnchantedPlayer: true));
        aura.AttachAura(game.Bob);
        var bobLife = game.Bob.LifeTotal;
        var carolLife = game.Carol.LifeTotal;
        game.Bob.GainLife(3);
        game.Carol.GainLife(3);

        aura.AttachAura(game.Carol);
        game.Bob.GainLife(3);
        game.Carol.GainLife(3);

        Assert.Equal(bobLife + 3, game.Bob.LifeTotal);
        Assert.Equal(carolLife + 3, game.Carol.LifeTotal);
    }

    private static Card AddRule(TestGame game, FrameDef frame)
    {
        var name = frame is LifeGainReplacementDef gain ? $"Life rule {gain.Change}" : "Life prohibition";
        var definition = CardDefinition.Enchantment(name, "{0}").WithAbility(frame).Build();
        return game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
    }
}
