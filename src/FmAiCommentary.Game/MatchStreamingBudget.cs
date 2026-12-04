namespace FmAiCommentary;

internal sealed class MatchStreamingBudget
{
    internal const decimal YuanPerCharacter = 1.50m / 10000;
    internal const decimal MaxYuan = int.MaxValue * YuanPerCharacter;

    private readonly object gate = new();
    private bool stopped;
    internal int Used { get; private set; }
    internal int Limit { get; private set; }
    internal bool CanRequest
    {
        get { lock (gate) return !stopped && Used < Limit; }
    }

    internal MatchStreamingBudget(decimal yuan) => SetLimit(yuan);

    internal void SetLimit(decimal yuan)
    {
        lock (gate)
        {
            var limit = (int)decimal.Floor(yuan / YuanPerCharacter);
            if (Limit != limit)
            {
                Limit = limit;
                stopped = Used >= Limit;
            }
        }
    }

    internal bool CanFit(int characters)
    {
        lock (gate) return !stopped && characters > 0 && characters <= Limit - Used;
    }

    internal void StopIfUnaffordable(int characters)
    {
        lock (gate)
            if (characters > Limit - Used)
                stopped = true;
    }

    private bool CheckAvailable(int characters)
    {
        if (stopped || characters <= 0)
            return false;
        if (characters <= Limit - Used)
            return true;
        stopped = true;
        return false;
    }

    internal bool TryReserve(int characters)
    {
        lock (gate)
        {
            if (!CheckAvailable(characters))
                return false;
            Used += characters;
            return true;
        }
    }
}
