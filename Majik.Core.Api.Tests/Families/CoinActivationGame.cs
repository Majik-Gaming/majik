using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Checks each printed arm and the costs that preceded the flip, even with a different controller.</summary>
internal static class CoinActivationGame
{
    internal const string Partition = "flip-coins";
    private const string Opener = ": Flip a coin. ";
    private const string Sweep = "If you win the flip, destroy all nonland permanents";
    private const string Phase = "If you win the flip, this creature phases out. If you lose the flip, sacrifice this creature";
    private const string Raise = "If you win the flip, you gain 6 life";
    private const string Return = "If you win the flip, return this creature to its owner's hand. If you lose the flip, sacrifice this creature";
    private const string Artifact = "If you win the flip, destroy target artifact and untap this creature. If you lose the flip, sacrifice this creature";
    private const string Box = "If you win the flip, sacrifice this artifact and draw three cards";
    private const string Treasure = "If you win the flip, create a Treasure token";

    internal static bool Reads(string line) => Branch(line) is not null;

    private static string? Branch(string line)
    {
        var split = line.IndexOf(Opener, StringComparison.Ordinal);
        if (split < 0) return null;
        var text = line[(split + Opener.Length)..].TrimEnd('.');
        return text is Sweep or Phase or Raise or Return or Box or Artifact or Treasure ? text : null;
    }

    internal static async Task<bool?> Play(TestGame game, Player you, Permanent source, string line, CoinFace call,
        string? change = null, string? missing = null, int lifeMultiplier = 1, int tokenMultiplier = 1)
    {
        var branch = Branch(line);
        var costs = line[..line.IndexOf(Opener, StringComparison.Ordinal)].Split(", ");
        var mana = string.Concat(costs.Where(cost => cost.StartsWith('{') && cost != "{T}"));
        var taps = costs.Contains("{T}");
        var life = costs.Contains("Pay 3 life") ? 3 : 0;
        var before = you.LifeTotal;
        var target = branch == Artifact ? game.Place(game.Players.First(seat => seat != you), "Sol Ring") : null;
        var otherArtifact = branch == Artifact ? game.Place(you, "Sol Ring") : null;
        if (branch == Box)
            while (you.Zones.Library.Count < 3)
                game.Place(you, "Island", ZoneType.Library);
        var cardsBefore = you.Zones.Hand.Count;
        var libraryBefore = you.Zones.Library.Count;
        var swept = branch == Sweep
            ? game.Players.SelectMany(player => new[] { "Grizzly Bears", "Sol Ring", "Fervor" }
                .Select(name => game.Place(player, name))).ToArray() : [];
        var lands = branch == Sweep
            ? game.Players.Select(player => game.Place(player, "Forest")).ToArray() : [];
        source.ClearSummoningSickness();
        if (missing == "tap") source.Tap();
        if (missing == "mana") foreach (var land in lands) game.Leave(land, ZoneType.Exile);
        else if (mana.Length > 0) game.AddMana(you, mana);
        if (missing == "life") you.LifeTotal = 2;

        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
            candidate => candidate.Definition is ActivatedAbilityDef { Effect: EffectDef.FlipCoins });
        var flips = game.Record<CoinFlippedEvent>();
        var moves = game.Record<CardMovedEvent>();
        var treasureBefore = you.Zones.Battlefield.CardsView.Count(card =>
            card is Permanent { IsToken: true } token && token.HasSubtype(CardSubtype.Treasure));
        game.Script(you).QueueMode((int)call);
        var allowed = missing switch
        {
            "tap" => !taps,
            "mana" => mana is "" or "{0}",
            "life" => life == 0,
            _ => true,
        };
        if (missing is not null and not "target" && allowed) return null;
        Assert.Equal(allowed, await game.ActivateAsync(you, ability, target is null ? [] : [target]));
        if (!allowed)
        {
            Assert.Empty(flips);
            return null;
        }
        Assert.Equal(taps, source.IsTapped);
        Assert.Equal(before - life, you.LifeTotal);
        Assert.Equal(0, you.ManaPool.Total);
        Assert.All(lands, land => Assert.False(((Permanent)land).IsTapped));
        Assert.Empty(flips);

        if (change == "control") source.ChangeController(game.Players.First(seat => seat != you));
        if (change is "leave" or "return")
        {
            game.Leave(source, ZoneType.Exile);
            if (change == "return") game.Enter(you, source);
        }

        if (missing == "target")
        {
            game.Leave(target!, ZoneType.Exile);
            await game.ResolveAsync();
            Assert.Empty(flips);
            Assert.True(source.IsTapped);
            Assert.Equal(ZoneType.Battlefield, source.Zone);
            return null;
        }

        await game.ResolveAsync();
        var flip = Assert.Single(flips);
        Assert.Same(you, flip.Flipper);
        Assert.Equal(call, flip.Call);
        var won = flip.Face == call;
        Assert.Equal(won, flip.Won);
        var former = change is null or "control";

        switch (branch)
        {
            case Sweep:
                Assert.All(swept, card => Assert.Equal(won ? ZoneType.Graveyard : ZoneType.Battlefield, card.Zone));
                Assert.All(lands, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
                if (former && won) Assert.Contains(moves, move => move.Card == source && move.ToZone == ZoneType.Graveyard);
                if (former && !won) Assert.True(source.IsPresentOnBattlefield);
                break;
            case Phase:
                Assert.Equal(former && won, source.IsPhasedOut);
                if (change is null) Assert.Equal(won ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
                break;
            case Raise:
                Assert.Equal(before - 3 + (won ? 6 * lifeMultiplier : 0), you.LifeTotal);
                break;
            case Return:
                if (former && won)
                {
                    Assert.Contains(moves, move => move.Card == source && move.ToZone == ZoneType.Hand);
                    if (!source.IsToken) Assert.Contains(source, source.Owner!.Zones.Hand.CardsView);
                }
                else if (change is null) Assert.Contains(moves, move => move.Card == source && move.ToZone == ZoneType.Graveyard);
                break;
            case Artifact:
                Assert.Equal(won ? ZoneType.Graveyard : ZoneType.Battlefield, target!.Zone);
                Assert.Equal(ZoneType.Battlefield, otherArtifact!.Zone);
                if (former && won) Assert.False(source.IsTapped);
                if (change is null) Assert.Equal(won ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
                break;
            case Box:
                Assert.Equal(cardsBefore + (won ? 3 : 0), you.Zones.Hand.Count);
                Assert.Equal(libraryBefore - (won ? 3 : 0), you.Zones.Library.Count);
                if (change is null) Assert.Equal(won ? ZoneType.Graveyard : ZoneType.Battlefield, source.Zone);
                break;
            case Treasure:
                Assert.Equal(treasureBefore + (won ? tokenMultiplier : 0), you.Zones.Battlefield.CardsView.Count(card =>
                    card is Permanent { IsToken: true } token && token.HasSubtype(CardSubtype.Treasure)));
                break;
        }
        return won;
    }
}
