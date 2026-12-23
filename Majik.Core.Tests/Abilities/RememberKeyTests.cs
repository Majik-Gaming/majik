using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Abilities;

/// <summary>CR 603.5: the identity a remembered "you may" answer is kept under never names two abilities.</summary>
public sealed class RememberKeyTests : IDisposable
{
    private readonly TestGame _game = new();

    public void Dispose() => _game.Dispose();

    private static List<TriggeredAbility> Asking(ICard card) =>
        card.Abilities.OfType<TriggeredAbility>().Where(t => t.OptionalPrompt is not null).ToList();

    private static string? Key(TriggeredAbility ability) =>
        ability.RememberKey(ability.OptionalPrompt!.Value, ability.OptionalPrompt.Value);

    private Permanent On(string name) => (Permanent)_game.Place(_game.Alice, name);

    private Permanent CopyOf(string name)
    {
        var clone = On("Clone");
        using (_game.Game.EnterScope()) CopyEffects.RegisterCopy(_game.Services.Effects, clone, On(name));
        return clone;
    }

    private static TriggeredAbility Draws(ICard on, Majik.Core.Players.Player you) => new(on, you,
        new EventTriggerCondition<Majik.Core.Events.StepStartedEvent>((_, _) => true), effects: [],
        optionalPrompt: OptionalTriggerBinder.PromptForEffect(on.Name, "draw a card"));

    [Fact]
    public void CopiesOfDifferentCards_NeverShareAKey()
    {
        // CR 707.2: each Clone has another card's ability, asked as "Clone: draw a card?".
        var one = Asking(CopyOf("Harvester of Souls")).Should().ContainSingle().Subject;
        var other = Asking(CopyOf("Soul of the Harvest")).Should().ContainSingle().Subject;

        Key(one).Should().BeNull();
        Key(other).Should().BeNull();
    }

    [Fact]
    public void AGainedAbility_HasNoKey_AndLeavesThePrintedOneItsOwn()
    {
        var harvester = On("Harvester of Souls");
        var printed = Asking(harvester).Single();
        var before = Key(printed);
        before.Should().NotBeNull();

        var gained = Draws(harvester, _game.Alice);
        _game.Services.Effects.Register(AbilityEffects.Gains(harvester, GrantedAbility.Of(gained, "a gained ability")));

        Asking(harvester).Should().Contain(gained);
        Key(gained).Should().BeNull("CR 613.1f: it is another object's text");
        Key(printed).Should().Be(before);
    }

    [Fact]
    public void AGainedAbility_HasNoKey_OnceTheGrantIsGone()
    {
        var harvester = On("Harvester of Souls");
        var gained = Draws(harvester, _game.Alice);
        _game.Services.Effects.Register(AbilityEffects.Gains(harvester, GrantedAbility.Of(gained, "a gained ability")));
        Asking(harvester).Should().Contain(gained);
        harvester.RemoveAbility(gained);

        Key(gained).Should().BeNull("CR 113.7a: it still resolves");
    }

    [Fact]
    public void TwoPrintedAbilitiesInTheSameWords_HaveTheirOwnKeys()
    {
        var card = new Creature("Twin Asker", "{1}", 1, 1);
        card.SetOwner(_game.Alice);
        card.ChangeController(_game.Alice);
        card.AddAbility(Draws(card, _game.Alice));
        card.AddAbility(Draws(card, _game.Alice));
        _game.Place(_game.Alice, card);

        var keys = Asking(card).Select(Key).ToList();
        keys.Should().HaveCount(2).And.NotContainNulls().And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void AToken_HasNoKey_ForItsNameDoesNotSayWhatItDoes()
    {
        var token = new Creature("Spirit", "", 1, 1) { IsToken = true };
        token.SetOwner(_game.Alice);
        token.ChangeController(_game.Alice);
        token.AddAbility(Draws(token, _game.Alice));
        _game.Place(_game.Alice, token);

        Key(Asking(token).Single()).Should().BeNull("CR 111.4");
    }

    [Fact]
    public void APermanentAnotherPlayerNowControls_IsAskedAbout()
    {
        // "This creature" is now an opponent's: a remembered yes was not about that.
        var mauler = On("Taurean Mauler");
        var ability = Asking(mauler).Single();
        Key(ability).Should().NotBeNull();

        ability.NoteSourceWhenTriggered(waitsForTheStack: false);
        mauler.ChangeController(_game.Bob);

        Key(ability).Should().BeNull();
    }

    [Fact]
    public void ACardThatDied_KeepsItsKey()
    {
        var fisher = On("Aven Fisher");
        var ability = Asking(fisher).Single();
        var before = Key(ability);

        _game.Leave(fisher, ZoneType.Graveyard);

        Key(ability).Should().NotBeNull().And.Be(before);
    }

    /// <summary>The question of a keyed ability is a whole printed line's instruction. A prompt worded short of
    /// its line ("draw a card" for "draw a card. If you do, ...") would remember more than the player was asked.</summary>
    [Fact]
    [Trait("Category", "Guard")]
    public void EveryKeyInThePool_ComesFromAPrintedLineThatMayBeRemembered()
    {
        var wrong = new List<string>();
        var keyed = 0;
        foreach (var entity in EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue))
        {
            if (entity.OracleText?.Contains("you may", StringComparison.OrdinalIgnoreCase) != true) continue;
            using var game = new TestGame();
            var abilities = Asking(game.Game.CreateCard(game.Alice, entity.Name)).Where(a => Key(a) is not null).ToList();
            if (abilities.Count == 0) continue;
            keyed += abilities.Count;
            var printed = OptionalTriggerBinder.TriggerLines(entity.OracleText)
                .Where(OptionalTriggerBinder.IsOptional)
                .Select(line => OptionalTriggerBinder.PromptFor(entity.Name, line))
                .Where(prompt => prompt.Rememberable)
                .Select(prompt => prompt.Question)
                .ToList();
            if (abilities.Any(a => !printed.Remove(a.OptionalPrompt!.Value.Question))) wrong.Add(entity.Name);
        }

        wrong.Should().BeEmpty();
        keyed.Should().BeGreaterThan(0);
    }
}
