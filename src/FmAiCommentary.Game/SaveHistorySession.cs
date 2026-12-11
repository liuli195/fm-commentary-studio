using System;

namespace FmAiCommentary;

internal sealed class SaveHistorySession
{
    internal event Action<bool> LoadResult;
    private bool awaitingLoadResult;
    private bool pending;
    private bool leftWorld;
    private bool hasLoadedCareer;
    internal bool Pending => pending;
    internal GameDataLibrary Data { get; set; }
    internal long Generation { get; private set; }

    internal void Loading(bool currentlyInWorld)
    {
        pending = true;
        awaitingLoadResult = true;
        leftWorld = !currentlyInWorld;
    }

    internal void Failed()
    {
        ReportLoadResult(false);
        ClearPending();
    }

    private void ClearPending()
    {
        pending = false;
    }

    private void ReportLoadResult(bool loaded)
    {
        if (!awaitingLoadResult) return;
        awaitingLoadResult = false;
        LoadResult?.Invoke(loaded);
    }

    internal void ConfirmLoaded()
    {
        ReportLoadResult(true);
        if (pending)
            leftWorld = true;
    }

    internal bool ShouldPollCommentary(bool enabled, bool? inWorld, bool atMenu)
    {
        if (inWorld.HasValue) Observe(inWorld.Value, atMenu);
        return enabled;
    }

    internal bool Observe(bool inWorld, bool atMenu)
    {
        if (!inWorld)
        {
            leftWorld = true;
            if (atMenu && !pending) Data = null;
            if (!atMenu || !hasLoadedCareer)
                return false;
            hasLoadedCareer = false;
            Generation++;
            return true;
        }
        if (!pending || !leftWorld)
            return false;
        Data = null;
        hasLoadedCareer = true;
        Generation++;
        ClearPending();
        return true;
    }
}
