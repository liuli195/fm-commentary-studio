namespace FmAiCommentary;

internal sealed class MatchStreamingBudget
{
    internal const decimal YuanPerCharacter = 1.50m / 10000;

    private readonly object gate = new();
    private bool stopped;
    internal int Used { get; private set; }
    internal int Limit { get; private set; }
    internal bool CanRequest
    {
        get { lock (gate) return !stopped && Used < Limit; }
    }

    internal MatchStreamingBudget(decimal yuan) => SetLimit((int)decimal.Floor(yuan / YuanPerCharacter));
    internal MatchStreamingBudget(int characters) => SetLimit(characters);

    internal void SetLimit(int limit)
    {
        lock (gate)
        {
            if (Limit != limit)
            {
                Limit = limit;
                stopped = Used >= Limit;
            }
        }
    }

    internal void Release(int characters)
    {
        lock (gate)
        {
            Used -= characters;
            stopped = Used >= Limit;
        }
    }

    internal bool TryReserve(int characters)
    {
        lock (gate)
        {
            if (stopped || characters <= 0)
                return false;
            if (characters > Limit - Used)
            {
                stopped = true;
                return false;
            }
            Used += characters;
            return true;
        }
    }
}
