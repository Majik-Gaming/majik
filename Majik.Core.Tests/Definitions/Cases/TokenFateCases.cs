using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TokenFateCase : RecordCase<TokenFate>
{
    protected override TokenFate Make() => new(TokenFateAction.Sacrifice, TokenFateTiming.YourNextEndStep, TokenFateReference.ThoseTokens);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Action = TokenFateAction.Exile },
        Make() with { Timing = TokenFateTiming.EndOfCombat },
        Make() with { Reference = TokenFateReference.It },
    ];
}

internal sealed class CreatedTokenHasteCase : RecordCase<CreatedTokenHaste>
{
    protected override CreatedTokenHaste Make() => new(CreatedTokenHasteReference.They, UntilEndOfTurn: true);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Reference = CreatedTokenHasteReference.It },
        Make() with { UntilEndOfTurn = false },
    ];
}

internal sealed class CreatedTokenCase : RecordCase<Affected.CreatedToken>
{
    protected override Affected.CreatedToken Make() => new(Affected.TokenAttachWording.Then);

    internal override IEnumerable<object> Different() =>
        [new Affected.CreatedToken(Affected.TokenAttachWording.And), new Affected.CreatedToken(Affected.TokenAttachWording.Optional)];
}
