using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Project item 352460973: what both bots aim a slot of several targets at (CR 601.2c, 603.3d): their own
/// permanents for a help and opponents' for a harm, at two and four seats and at a wide board.</summary>
[Trait("Category", "Guard")]
public sealed class BotSeveralTargetsTests
{
    private static TestGame Seats(int seats, bool client)
    {
        var game = new TestGame(bob: new(), carol: seats > 2 ? new() : null, dave: seats > 2 ? new() : null);
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default"))
            : new HeuristicBotAgent());
        return game;
    }

    private static List<Permanent> Bears(TestGame game, Player owner, int count) =>
        Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(owner, "Grizzly Bears")).ToList();

    private static Card Wings(Player owner)
    {
        var card = CardDefinition.Creature("Fixture Herald", "", 1, 1).WithAbility(new TriggeredAbilityDef(
            new TriggerDef.EntersSelf("this creature"),
            new EffectDef.GrantKeywords(new Affected.Target(0, Distributive: true) { NoEach = true },
                Seq.Of(new AbilityDef.Keyword("Flying")), DurationDef.UntilEndOfTurn),
            Seq.Of(TargetPhraseFamily.Describe(new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), 0, 7,
                new TargetRules())))));
        return (Card)DefinitionBuild.Build(card.Build(), owner);
    }

    public static TheoryData<int, bool, int> Boards() => new()
    {
        { 2, false, 4 }, { 4, false, 4 }, { 2, true, 4 }, { 4, true, 4 }, { 2, false, 60 }, { 2, true, 60 },
    };

    [Theory]
    [MemberData(nameof(Boards))]
    public async Task AHelpGoesOnlyToTheBotsOwn(int seats, bool client, int own)
    {
        using var game = Seats(seats, client);
        var mine = Bears(game, game.Alice, own);
        var theirs = game.Players.Skip(1).SelectMany(foe => Bears(game, foe, 2)).ToList();

        var herald = (Permanent)game.Enter(game.Alice, Wings(game.Alice));
        await game.ResolveAsync();

        theirs.Should().NotContain(t => CombatAbilities.HasKeyword(t, "Flying"));
        mine.Append(herald).Count(m => CombatAbilities.HasKeyword(m, "Flying")).Should().Be(Math.Min(7, own + 1));
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public async Task AHarmGoesOnlyToOpponents(int seats, bool client, int theirs)
    {
        using var game = Seats(seats, client);
        var mine = Bears(game, game.Alice, 3);
        var foes = Bears(game, game.Bob, theirs);

        game.Enter(game.Alice, "Armaggon, Future Shark");
        await game.ResolveAsync();

        mine.Should().OnlyContain(m => m.Zone == ZoneType.Battlefield);
        foes.Count(f => f.Zone == ZoneType.Graveyard).Should().Be(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithNothingToHarmTheBotDestroysNothingOfItsOwn(bool client)
    {
        using var game = Seats(2, client);
        var mine = Bears(game, game.Alice, 3);

        var shark = (Permanent)game.Enter(game.Alice, "Armaggon, Future Shark");
        await game.ResolveAsync();

        mine.Append(shark).Should().OnlyContain(m => m.Zone == ZoneType.Battlefield);
        game.Services.Stack.Count.Should().Be(0);
    }
}
