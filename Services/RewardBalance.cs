namespace AncientServer.Services;

// CODEX-REVIEW: reject an invalid reward before changing persisted state.
internal static class RewardBalance
{
    public static int Add(int balance, int reward)
    {
        if (balance < 0 || reward < 0)
            throw new ArgumentOutOfRangeException(nameof(reward), "Баланс и награда должны быть неотрицательными.");
        return checked(balance + reward);
    }
}
