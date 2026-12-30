using System.Diagnostics;

namespace EveOPreview.RenderingSmoke;

internal static partial class Program
{
    private sealed partial class SoakCycling
    {
        // Partition by generated requests, never by dispatch or first foreground match.
        // A late reply keeps its original sequence even after a reversal to the same HWND.
        private static object Analyze(Mark[] events, int rate)
        {
            static double Ms(long ticks) => 1000d * ticks / Stopwatch.Frequency;
            static object? Distribution(List<double> samples)
            {
                if (samples.Count == 0) return null;
                samples.Sort();
                int half = samples.Count / 2;
                return new
                {
                    Median = (samples[(samples.Count - 1) / 2] + samples[half]) / 2,
                    P95 = Percentile(samples, .95), P99 = Percentile(samples, .99), Max = samples[^1]
                };
            }

            long cleanup = events.First(e => e.Stage == "Cleanup").Ticks;
            var live = events.TakeWhile(e => e.Ticks < cleanup).ToArray();
            var requests = live.Where(e => e.Stage == "Request").ToArray();
            var bySequence = live.ToLookup(e => e.Sequence);
            var pending = new HashSet<int>();
            var latency = new List<double>();
            var gaps = new List<double>();
            int late = 0, superseded = 0, failed = 0, productive = 0, wrong = 0, missing = 0, stale = 0;
            int lost = 0, lostAfterAcceptance = 0, reversals = 0, reversedAfterAcceptance = 0, returns = 0;
            int lateOld = 0, beforeCall = 0, lateReplies = 0, wrongBorder = 0, wrongVerifiedBorder = 0;
            long borderLead = 0, borderLag = 0;
            int focus = -1, border = -1, index = 0;
            void Update(Mark e)
            {
                if (e.Stage == "State") focus = e.Value == 7 ? e.Slot : -1;
                if (e.Stage == "Border") border = e.Slot;
            }

            for (int i = 0; i < requests.Length; i++)
            {
                var request = requests[i];
                int target = request.Slot;
                bool final = i + 1 == requests.Length;
                long start = request.Ticks, stop = final ? cleanup : requests[i + 1].Ticks;
                if (!final) gaps.Add(Ms(stop - start));
                var trace = bySequence[request.Sequence];
                if (!trace.Any(e => e.Stage == "Select")) missing++;
                if (trace.Any(e => (e.Stage is "Select" or "Accepted") && e.Slot != target)) wrong++;
                long call = trace.FirstOrDefault(e => e.Stage == "ForegroundCall").Ticks;
                if (call == 0) call = long.MaxValue;
                if (trace.Any(e => e.Stage == "Accepted" && e.Ticks >= stop)) lateReplies++;

                // State and Border are change records. Retain the last values across requests.
                while (index < live.Length && live[index].Ticks < start) Update(live[index++]);
                int previous = i == 0 ? focus : requests[i - 1].Slot;
                bool gained = focus == target, verified = false, lostFocus = false, lostVerified = false;
                bool reversed = false, reversedVerified = false, returned = false;
                pending.Remove(target);
                long last = start;
                void Accumulate(long until)
                {
                    if (border == target && focus != target) borderLead += until - last;
                    if (border != target && focus == target) borderLag += until - last;
                    last = until;
                }
                while (index < live.Length && live[index].Ticks < stop)
                {
                    var e = live[index++];
                    Accumulate(e.Ticks);
                    Update(e);
                    if (e.Stage == "Selected" && e.Ticks >= call && e.Slot != target) stale++;
                    if (e.Stage == "Accepted" && e.Sequence == request.Sequence && e.Slot == target && !verified)
                    {
                        verified = gained = true;
                        latency.Add(Ms(e.Ticks - start));
                        if (latency[^1] > 1000d / rate) late++;
                        if (!final) productive++;
                    }
                    if (e.Stage != "State") continue;
                    gained |= focus == target;
                    if (focus == target) continue;
                    lostFocus |= gained;
                    lostVerified |= verified;
                    if (focus <= 0) continue;
                    if (pending.Remove(focus))
                    {
                        if (e.Ticks < call) beforeCall++;
                        else lateOld++;
                    }
                    reversed |= gained;
                    reversedVerified |= verified;
                    returned |= gained && focus == previous;
                }
                Accumulate(stop);
                if (!gained) pending.Add(target);
                if (!verified && final) failed++;
                if (!verified && !final) superseded++;
                if (lostFocus) lost++;
                if (lostVerified) lostAfterAcceptance++;
                if (reversed) reversals++;
                if (reversedVerified) reversedAfterAcceptance++;
                if (returned) returns++;
                if (border != target) wrongBorder++;
                if (verified && border != target) wrongVerifiedBorder++;
            }

            // Only nonfinal windows expose a full measured request interval. Exclude the final observation tail from rates.
            double seconds = gaps.Sum() / 1000;
            return new
            {
                Requests = requests.Length, RequestedHz = rate, GeneratedHz = seconds > 0 ? gaps.Count / seconds : 0,
                AcceptedHz = seconds > 0 ? productive / seconds : 0, IntervalMs = Distribution(gaps),
                Verified = latency.Count, LatencyMs = Distribution(latency), Late = late, Superseded = superseded, Failed = failed,
                Wrong = wrong, Missing = missing, StaleSelections = stale, Lost = lost, LostAfterAcceptance = lostAfterAcceptance,
                Reversals = reversals, ReversedAfterAcceptance = reversedAfterAcceptance, ReturnsToPrevious = returns,
                EarlierFocusAfterCall = lateOld, EarlierFocusBeforeCall = beforeCall, SupersededReplies = lateReplies,
                WrongBorder = wrongBorder, WrongVerifiedBorder = wrongVerifiedBorder, BorderLeadMs = Ms(borderLead), BorderLagMs = Ms(borderLag),
                TailMs = requests.Length == 0 ? 0 : Ms(cleanup - requests[^1].Ticks),
                GuardWaitMs = Ms(events.FirstOrDefault(e => e.Stage == "GuardWait").Value),
                UserInput = live.Count(e => e.Stage == "UserInput"), External = live.Count(e => e.Stage == "External"),
                CleanupRestores = events.Count(e => e.Stage == "CleanupRestore"),
                Minimized = events.Count(e => e.Stage == "Iconic"), Restored = events.Count(e => e.Stage == "Restored"),
                StillMinimized = events.Where(e => e.Stage is "Iconic" or "Restored").GroupBy(e => e.Slot)
                    .Count(group => group.Last().Stage == "Iconic")
            };
        }
    }
}
