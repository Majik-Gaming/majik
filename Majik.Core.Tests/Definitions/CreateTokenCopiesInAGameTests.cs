using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary><see cref="EffectDef.CreateTokenCopies"/> for more than one token, in games of a spell built from its record
/// (CR 107.3, 111.1, 603.6a, 614.16, 704.5j, 707.2).</summary>
public sealed class CreateTokenCopiesInAGameTests : IDisposable
{
    private readonly TestGame _game = new(new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 20)]));

    public void Dispose() => _game.Dispose();

    private static EffectDef.CreateTokenCopies Copies(QuantityDef count) => new(new CopiedObject.Target(0), count);

    private Permanent Put(string name) => (Permanent)_game.Place(_game.Alice, name);

    private Permanent[] Tokens => [.. _game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.IsToken)];

    private async Task Cast(QuantityDef count, Permanent target, string cost = "{U}", int? x = null, string mana = "U")
    {
        var spell = DefinitionBuild.Build(CardDefinition.Sorcery("Fixture Copies", cost)
            .Spell(static t => t.Target("target permanent"), Copies(count)), _game.Alice);
        _game.Place(_game.Alice, spell, ZoneType.Hand);
        _game.SetTurn(_game.Alice);
        _game.AddMana(_game.Alice, mana);
        if (x is { } announced) _game.Script(_game.Alice).QueueX(announced);
        (await _game.CastAsync(_game.Alice, spell, target)).Should().BeTrue();
        await _game.ResolveAsync();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public async Task ADoubler_DoublesTheWholeNumber_InOneCreation(int count)
    {
        var asked = new List<int>();
        _game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>((_, _) => true, (intent, _) =>
        {
            asked.Add(intent.Count);
            return intent with { Count = intent.Count * 2 };
        }));

        await Cast(new QuantityDef.Fixed(count), Put("Grizzly Bears"));

        asked.Should().Equal(count);
        Tokens.Should().HaveCount(count * 2).And.OnlyContain(t => t.Name == "Grizzly Bears");
    }

    [Fact]
    public async Task TokensMadeTogether_SeeEachOtherEnter()
    {
        await Cast(new QuantityDef.Fixed(3), Put("Soul Warden"));

        _game.Alice.LifeTotal.Should().Be(20 + 3 + 3 * 2, "the original sees three, and each token the other two (CR 603.6a)");
    }

    [Fact]
    public async Task SeveralCopiesOfALegend_LeaveOne()
    {
        await Cast(new QuantityDef.Fixed(3), Put("Isamaru, Hound of Konda"));

        _game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Isamaru, Hound of Konda");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task TheAnnouncedX_IsTheNumber(int x)
    {
        Copies(QuantityDef.AnnouncedX).ReadsAnnouncedX.Should().BeTrue("the cast must announce it (CR 107.3a)");
        Copies(new QuantityDef.Fixed(1)).ReadsAnnouncedX.Should().BeFalse();

        await Cast(QuantityDef.AnnouncedX, Put("Grizzly Bears"), "{X}{U}", x, new string('U', x + 1));

        Tokens.Should().HaveCount(x);
    }

    // The bot reads what the instruction is for from it, as it did from the hand-written cards.
    [Fact]
    public void TheInstruction_SaysItMakesTokens() =>
        Copies(new QuantityDef.Fixed(1)).Intent.Should().Be(BotIntent.Token);
}
