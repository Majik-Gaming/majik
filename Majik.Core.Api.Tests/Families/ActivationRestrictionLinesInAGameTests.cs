using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(CannotActivateFamily.FamilyName)]
public sealed class ActivationRestrictionLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Plays(CardEntity card, PrintedLine line) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => name == "Pithing Needle"
        ? new ActivationRestrictionsInAGameTests().PithingNeedle_NamingMutavault_StopsItsAnimation_ButNotItsManaAbility()
        : name == KarnLoyaltyInAGameTests.Karn
            ? new KarnLoyaltyInAGameTests().AnOpponentsEquipmentAnimatesAndDetaches_AndTheManaLockFollowsKarn(2)
            : PlayGroup(name, 2));

    public static TheoryData<string, int> Groups()
    {
        var rows = new TheoryData<string, int>();
        foreach (var name in new[] { "Cursed Totem", "Damping Matrix", "Collector Ouphe", "Null Rod", "Stony Silence",
                     "Clarion Conqueror", "Linvala, Keeper of Silence", KarnLoyaltyInAGameTests.Karn })
        {
            rows.Add(name, 2);
            rows.Add(name, 4);
        }
        return rows;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Groups))]
    public Task PrintedGroupsFollowTypesAndControllers(string name, int seats) =>
        name == KarnLoyaltyInAGameTests.Karn
            ? new KarnLoyaltyInAGameTests().AnOpponentsEquipmentAnimatesAndDetaches_AndTheManaLockFollowsKarn(seats)
            : PlayGroup(name, seats);

    private static async Task PlayGroup(string name, int seats)
    {
        using var game = Table.New(atLeast: seats);
        using var scope = game.Game.EnterScope();
        var yourElf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var theirElf = (Permanent)game.Place(game.Players[^1], "Llanowar Elves");
        var rock = (Permanent)game.Place(game.Bob, "Mind Stone");
        var walker = (Permanent)game.Place(game.Bob, "Karn, the Great Creator");
        var source = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!);
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        bool creatures = name is "Cursed Totem" or "Damping Matrix" or "Clarion Conqueror";
        bool artifacts = name is "Damping Matrix" or "Clarion Conqueror" or "Collector Ouphe" or "Null Rod" or "Stony Silence";
        Assert.Equal(creatures, Restricted(yourElf));
        Assert.Equal(creatures || name == "Linvala, Keeper of Silence", Restricted(theirElf));
        Assert.Equal(artifacts, Restricted(rock));
        Assert.Equal(name == "Clarion Conqueror", Restricted(walker));
        Assert.Equal(artifacts && name != "Damping Matrix", ActivatedAbilityRestrictions.IsManaAbilityRestricted(
            Assert.Single(rock.Abilities.OfType<IManaAbility>())));
        game.Leave(source, ZoneType.Graveyard);
        Assert.False(Restricted(theirElf));
        Assert.False(Restricted(rock));

        static bool Restricted(Permanent card) => ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(
            new ActivatedAbility(card, card.Controller!));
    }

    [Theory]
    [InlineData("Activated abilities of creature cards can't be activated.")]
    [InlineData("Activated abilities of creatures can't be activated during combat.")]
    [InlineData("Activated abilities of sources with the chosen name can't be activated.")]
    public void ARestrictionMustNameItsSourcesAndHaveItsOwnNameChoice(string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Artifact", OracleText = text };
        Assert.Null(new CannotActivateFamily().Read(card, text));
    }

    [Fact]
    public void TheEnteringPlayerCanNameACardDuringASynchronousMove()
    {
        using var game = new TestGame();
        game.Services.Replacements.AskNow = ask => ask(CancellationToken.None).GetAwaiter().GetResult();
        game.Script(game.Bob).QueueCardName("Mutavault");

        var needle = game.Enter(game.Bob, "Pithing Needle");

        Assert.Equal("Mutavault", CardNameChoice.ChosenFor(needle));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheNamedSourceCannotCycleFromTheHand(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var card = game.Place(game.Bob, "Street Wraith", ZoneType.Hand);
        game.Place(game.Bob, "Swamp", ZoneType.Library);
        var cycling = Assert.Single(card.Abilities.OfType<ActivatedAbility>(), ability => ability.Definition is CyclingDef);
        game.Script(game.Alice).QueueCardName("Street Wraith");
        var needle = await game.EnterAsync(game.Alice, "Pithing Needle");
        game.SetTurn(game.Bob);
        Assert.False(await game.ActivateAsync(game.Bob, cycling));
        Assert.Equal(20, game.Bob.LifeTotal);

        game.Leave(needle, ZoneType.Graveyard);
        Assert.True(await game.ActivateAsync(game.Bob, cycling));
        await game.ResolveAsync();
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CursedTotem_StopsManaAbilitiesOfCreatures(int seats)
    {
        const string name = "Cursed Totem";
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra,
            definitions: new Dictionary<string, CardDefinition>() { [name] = generated.Card!.Definition });
        using var scope = game.Game.EnterScope();
        var elves = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        elves.ClearSummoningSickness();
        var mana = Assert.Single(elves.Abilities.OfType<IManaAbility>());
        Assert.True(mana.CanActivate());

        var totem = await game.EnterAsync(game.Alice, name);
        Assert.False(mana.CanActivate());

        game.Leave(totem, ZoneType.Graveyard);
        Assert.True(mana.CanActivate());
    }

    /// <summary>CR 613.1f, 702.26b, 707.2. The lock by name and the lock of a group say nothing in the same cases: their source
    /// is phased out, has lost its abilities, is face down or is a copy of something else. Afterwards both are back.</summary>
    [Theory]
    [InlineData("Pithing Needle")]
    [InlineData("Damping Matrix")]
    public async Task ALockEndsWhileItsSourceDoesNotHaveTheAbility(string name)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var stone = (Permanent)game.Place(game.Bob, "Mind Stone");
        game.Script(game.Alice).QueueCardName("Mind Stone");
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        bool Stopped() => ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(new ActivatedAbility(stone, game.Bob));
        Assert.True(Stopped());

        // A copy of the game keeps the lock on its own source: the ability lost there is not lost here.
        var copy = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var copiedStone = (Permanent)copy.State.CardMap[stone.InstanceId];
        using (copy.Game.EnterScope())
        {
            bool StoppedInCopy() => ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(new ActivatedAbility(copiedStone, copiedStone.Controller!));
            Assert.True(StoppedInCopy());
            copy.Game.Services.Effects.Register(AbilityEffects.LoseAll((Permanent)copy.State.CardMap[source.InstanceId]));
            Assert.False(StoppedInCopy());
        }
        Assert.True(Stopped());

        PhaseGroups.Apply([source], []);
        Assert.False(Stopped());
        PhaseGroups.Apply([], [source]);
        Assert.True(Stopped());

        var lost = AbilityEffects.LoseAll(source);
        game.Services.Effects.Register(lost);
        Assert.False(Stopped());
        game.Services.Effects.Unregister(lost);
        Assert.True(Stopped());

        source.MarkFaceDown();
        Assert.False(Stopped());
        source.TurnFaceUp();
        Assert.True(Stopped());

        CopyEffects.RegisterCopy(game.Services.Effects, source, (Permanent)game.Place(game.Alice, "Honor of the Pure"), expiresAtEndOfTurn: true);
        Assert.False(Stopped());
        game.Services.Effects.ExpireEndOfTurn();
        Assert.True(Stopped());
    }
}
