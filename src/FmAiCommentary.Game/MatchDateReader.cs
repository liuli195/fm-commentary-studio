using System;
using SI.Bindable;
using SI.Core;
using FM.UI;

namespace FmAiCommentary;

internal sealed class MatchDateReader
{
    private Bindings binding;
    private Bindings.Key key;
    private Bindings.ValueChangedCallback callback;
    private int generation;
    internal string Date { get; private set; }

    internal void Observe(Bindings next, Il2CppSystem.Object owner)
    {
        if (next != null && binding?.Pointer == next.Pointer)
            return;
        Reset();
        if (next == null)
            return;
        try
        {
            var scope = generation;
            callback = (Action<Bindings.Key, TypedValue>)((_, value) =>
            {
                if (scope != generation)
                    return;
                try
                {
                    Date = null;
                    if (value != null && !value.IsNull && value.Get() is { } raw)
                    {
                        var day = FM.GamePlugin.GameDate.ToDateTime(raw.Unbox<FM.GamePlugin.GameDate>());
                        Date = SavedMatchHistory.CalendarDate(day.Year, day.Month, day.Day);
                    }
                }
                catch (Exception) { Date = null; }
            });
            binding = next;
            key = BindingUtils.Request(next, TypedValue.Create<GameReference>(GameReference.GetInstance()), "CurrentGameDate", owner, callback);
        }
        catch (Exception) { Reset(); }
    }

    internal void Reset()
    {
        generation++;
        if (callback != null)
        {
            try { BindingUtils.UnbindIfValid(ref key, callback); } catch (Exception) { }
        }
        callback = null;
        binding = null;
        key = default;
        Date = null;
    }
}
