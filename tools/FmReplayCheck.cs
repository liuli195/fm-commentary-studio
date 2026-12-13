using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using UnityEngine;
using SI.Match;
using W = FM.GamePlugin.Bindings.MarshallingWrappers.SI_Match_IPluginMatchInterface_NativeWrapper;
using P = FM.GamePlugin.Bindings.MarshallingWrappers.SI_Match_IPluginMatchPlaybackInterface_NativeWrapper;
using Arr = SI.Marshalling.MarshallingHelpers.Structs.CppArray;

[BepInPlugin("fm.replay.check", "FM Replay Check", "0.1.0")]
public sealed class Check : BasePlugin
{
    public override void Load()
    {
        AddComponent<ReplayReader>();
    }
}

public sealed class ReplayReader : MonoBehaviour
{
    public ReplayReader(IntPtr p) : base(p)
    {
    }

    static readonly string dir = Path.Combine(@"OUTPUT_ROOT", "Replay-" + Environment.ProcessId);
    static string prefix;
    string[] jobs;
    int current;
    long ended;
    static void Print(string s) => File.AppendAllText(prefix + ".log", DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + "\n");
    W w;
    P p;
    MatchHandle h;
    GCHandle pin;
    int step, seq;
    long next, start;
    bool live;
    int last, stop, cycles;
    MatchStopReason reason;
    void Start()
    {
        // Never consume an old queue when the OS reuses a process id.
        if (File.Exists(dir + ".queue") || File.Exists(dir + ".done"))
        {
            step = -1;
            return;
        }
        File.WriteAllText(dir + ".ready", "Load the career first. Do not start at the main menu.");
    }

    void Update()
    {
        if (step < 0 || Environment.TickCount64 < next)
            return;
        next = Environment.TickCount64 + 12;
        try
        {
            if (step == 0)
            {
                if (jobs == null)
                {
                    if (!File.Exists(dir + ".queue"))
                    {
                        next += 400;
                        return;
                    }

                    jobs = File.ReadAllLines(dir + ".queue");
                }

                if (current >= jobs.Length || File.Exists(dir + ".end"))
                {
                    step = -1;
                    File.WriteAllText(dir + ".done", current.ToString());
                    return;
                }

                prefix = dir + "-" + current.ToString("D2");
                step = 1;
                seq = last = stop = cycles = 0;
                ended = 0;
                reason = MatchStopReason.NotStopped;
                var job = jobs[current].Split('\t');
                var bytes = File.ReadAllBytes(job[1]);
                if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) != job[0])
                    throw new InvalidDataException("file changed");
                Print("input " + job[0] + " " + Path.GetFileName(job[1]));
                w = W.GetInstance().Cast<W>();
                pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                var cfg = new PluginMatchSetupConfig
                {
                    m_flags = PluginMatchSetupFlags.LoadingPkm,
                    m_userTeamID = -1,
                    m_pkmBytes = pin.AddrOfPinnedObject(),
                    m_pkmByteCount = bytes.Length
                };
                Print("setup");
                var setup = w.Setup(cfg);
                h = setup.m_handle;
                Print($"handle {h.m_handle} entities {setup.entityCount} version {setup.m_matchEngineVersion} valid {h.IsValid()}");
                if (!h.IsValid() || !w.IsHandleValid(h))
                {
                    Print("invalid handle");
                    Finish();
                    return;
                }

                live = true;
                p = w.GetPlaybackInterface(h).Cast<P>();
                Print("init");
                p.OnPlaybackInitialization();
                start = Environment.TickCount64;
                Print("max " + p.GetMaxMatchTime());
            }

            var elapsed = Environment.TickCount64 - start;
            bool advance = elapsed > 500;
            p.PluginDataUpdate();
            var s = p.Tick(advance ? 0.15f : 0f);
            int n = checked((int)s.matchEventsUpdateSize);
            if (step < 6 || step % 100 == 0 || n > 0)
                Print($"tick {step} advance {advance} max {p.GetMaxMatchTime()} now {s.TimeSlice} score {s.HomeGoals}-{s.AwayGoals} flags {s.Flags} count {n} stops {s.matchStopTimeInfosUpdateSize} phase {w.GetSimulationPeriod(h)} hi {p.GetHighlightPeriodEndTime()}");
            step++;
            if (n >= 50000)
                throw new InvalidDataException("event count");
            if (n > 0)
            {
                var ev = new MatchEvent[n];
                var buf = GCHandle.Alloc(ev, GCHandleType.Pinned);
                try
                {
                    var result = P.SI_Match_IPluginMatchPlaybackInterface_RequestMatchEventsUpdate(p.nativeRef, new Arr { data = buf.AddrOfPinnedObject(), count = (UIntPtr)n });
                    last = ev[n - 1].TimeSlice;
                    var sb = new StringBuilder();
                    for (int i = 0; i < n; i++)
                    {
                        var e = ev[i];
                        sb.AppendLine($"{seq}\t{result.FirstEventIndex + i}\t{e.TimeSlice}\t{e.CommentaryEvent}\t{(int)e.PlayerTeams}\t{e.PlayerID1}\t{e.PlayerID2}\t{e.PlayerID3}\t{e.PlayerID4}\t{e.PlayerID5}\t{e.PlayerID6}\t{e.Data1}\t{(int)e.Flags}\t{e.DurationTimeSlices}");
                    }

                    File.AppendAllText(prefix + ".tsv", sb.ToString());
                    Print($"seq {seq++} first {result.FirstEventIndex} range {ev[0].TimeSlice}-{ev[n - 1].TimeSlice}");
                }
                finally
                {
                    buf.Free();
                }
            }

            int m = checked((int)s.matchStopTimeInfosUpdateSize);
            if (m >= 50000)
                throw new InvalidDataException("stop count");
            if (m > 0)
            {
                var stops = new StopTimeInfo[m];
                var b = GCHandle.Alloc(stops, GCHandleType.Pinned);
                try
                {
                    var fi = P.SI_Match_IPluginMatchPlaybackInterface_RequestMatchStopTimeInfosUpdate(p.nativeRef, new Arr { data = b.AddrOfPinnedObject(), count = (UIntPtr)m });
                    stop = stops[m - 1].StopTimeSlice;
                    reason = stops[m - 1].NextStopReason;
                    Print($"stops {fi} {m} {stop} {reason}");
                }
                finally
                {
                    b.Free();
                }
            }

            if (reason == MatchStopReason.EndOfGame && p.GetMaxMatchTime() >= stop)
            {
                if (ended == 0 || n > 0)
                {
                    ended = Environment.TickCount64;
                    p.Seek(stop);
                }

                if (Environment.TickCount64 - ended > 500 && w.GetSimulationPeriod(h) == MatchPeriod.FullTime)
                {
                    Print($"complete {s.HomeGoals} {s.AwayGoals} {stop} {s.TimeSlice}");
                    Finish();
                    return;
                }
            }
            // Cycle through the replay boundaries supplied by the engine.
            // These are for fast extraction only, not real-time audio scheduling.
            else if (advance && step % 4 == 0 && cycles < 1200)
            {
                cycles++;
                int hi = p.GetHighlightPeriodEndTime();
                int max = p.GetMaxMatchTime();
                int target = Math.Max(0, Math.Min(last, max));
                if (cycles < 4 || cycles % 20 == 0)
                    Print($"sync {target} {stop} {reason} {hi} clear {p.GetClearSyncRequest()} resend {p.GetResendSyncRequest()}");
                if (cycles == 1)
                    p.SendServerSyncRequest(0, 1, MatchStopReason.StartOfPeriod);
                else if (cycles % 5 == 0 && last > 0)
                {
                    Print($"seek to {last} -> {p.Seek(last)}");
                    p.SendServerSyncRequest(last, Math.Max(last, stop), reason);
                }
                else if (cycles % 5 == 3 && hi > 0)
                    p.SendServerSyncRequest(hi, hi, MatchStopReason.NotStopped);
                else if (cycles % 5 == 4 && stop > 0)
                    p.SendServerSyncRequest(stop, stop, reason);
                else if (stop > 0 && stop >= target)
                    p.SendServerSyncRequest(target, stop, reason);
                else
                    p.SendServerSyncRequest(target, Math.Max(target, last), MatchStopReason.NotStopped);
                if (max > 0 && target > s.TimeSlice)
                    p.Seek(target);
                if (cycles % 8 == 0)
                    p.SkipDeadSimTime();
            }

            if (elapsed > 110000 || File.Exists(dir + ".end"))
            {
                Print("incomplete");
                Finish();
            }
        }
        catch (Exception e)
        {
            if (prefix != null)
                Print(e.ToString());
            if (step > 0)
                Finish();
            step = -1;
        }
    }

    void Finish()
    {
        step = -1;
        if (live)
        {
            live = false;
            Print("shutdown");
            w.Shutdown(h);
        }

        if (pin.IsAllocated)
            pin.Free();
        Print("done");
        current++;
        step = 0;
        next = Environment.TickCount64 + 850;
    }

    void OnDestroy()
    {
        if (step > 0)
            Finish();
    }
}
