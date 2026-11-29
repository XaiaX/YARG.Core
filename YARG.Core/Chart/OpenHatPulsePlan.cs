// pattern: Functional Core
using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Extensions;

namespace YARG.Core.Chart
{
    /// <summary>Beat subdivisions for the visible open hi-hats of one difficulty, indexed by chart tick.</summary>
    public sealed class OpenHatPulsePlan
    {
        private const double TARGET_SECONDS = 0.4;
        private const double MAX_SECONDS = 0.5;
        private const double SECTION_SECONDS = 8;
        private static readonly float[] RATES = { 0.25f, 0.5f, 1f, 2f, 4f };

        private readonly float _songRate;
        private readonly List<(uint Tick, float Rate)> _changes = new();

        public bool HasTempoSections => _changes.Count != 0;

        private OpenHatPulsePlan(float songRate) => _songRate = songRate;

        // The layout preview runs at 120 BPM and has no chart.
        public static OpenHatPulsePlan Preview { get; } = new(ChooseRate(0.5));

        private static float ChooseRate(double quarterSeconds)
        {
            // Start with sixteenths, which also bound very slow and out-of-range tempos.
            float best = RATES[RATES.Length - 1];
            double error = double.PositiveInfinity;
            foreach (float rate in RATES)
            {
                double seconds = quarterSeconds / rate;
                double distance = Math.Abs(seconds - TARGET_SECONDS);
                if (seconds <= MAX_SECONDS && distance < error)
                {
                    best = rate;
                    error = distance;
                }
            }
            return best;
        }

        public static OpenHatPulsePlan FromChart(IReadOnlyList<EliteDrumNote> notes, SyncTrack sync)
            => FromOnsets(OpenHats(notes), sync);

        private static IEnumerable<EliteDrumNote> OpenHats(IReadOnlyList<EliteDrumNote> notes)
        {
            foreach (var chord in notes)
            {
                foreach (var note in chord.AllNotes)
                {
                    if (note.Pad != (int)EliteDrumNote.EliteDrumPad.HiHat || !note.IsOpen) continue;
                    yield return note;
                    break; // One sample per open-hat onset, including chord children.
                }
            }
        }

        /// <summary>Choose a subdivision from the tempos at the supplied onsets, in chart order.</summary>
        public static OpenHatPulsePlan FromOnsets(IEnumerable<EliteDrumNote> onsets, SyncTrack sync)
        {
            var samples = new List<(uint Tick, double Time, double QuarterSeconds)>();
            foreach (var note in onsets)
            {
                if (samples.Count > 0 && samples[^1].Tick == note.Tick) continue;
                var tempo = sync.Tempos.LowerBoundElement(note.Tick);
                if (tempo != null && tempo.SecondsPerBeat > 0 && !double.IsInfinity(tempo.SecondsPerBeat))
                    samples.Add((note.Tick, note.Time, tempo.SecondsPerBeat));
            }
            if (samples.Count == 0) return Preview;
            var periods = samples.Select(sample => sample.QuarterSeconds).ToArray();
            Array.Sort(periods);
            double median = (periods[(periods.Length - 1) / 2] + periods[periods.Length / 2]) / 2;
            // Allow five percent tempo drift around the median. At a subdivision boundary,
            // favor the faster pulse if the slower end of that cluster would exceed 500 ms.
            double slowerTypicalPeriod = periods[(int)Math.Ceiling((periods.Length - 1) * 0.9)];
            double reference = slowerTypicalPeriod <= median * 1.05 ? slowerTypicalPeriod : median;
            var plan = new OpenHatPulsePlan(ChooseRate(reference));

            float current = plan._songRate, candidate = current;
            double firstTime = 0, previousTime = double.NegativeInfinity;
            uint firstTick = 0;
            foreach (var sample in samples)
            {
                // Prefer returning to the song division. Hold an existing division through small tempo drifts.
                float desired = Fits(sample.QuarterSeconds / plan._songRate) ? plan._songRate
                    : Fits(sample.QuarterSeconds / current) ? current : ChooseRate(sample.QuarterSeconds);
                if (desired != candidate || sample.Time - previousTime > SECTION_SECONDS)
                {
                    candidate = desired;
                    firstTick = sample.Tick;
                    firstTime = sample.Time;
                }
                previousTime = sample.Time;
                if (candidate == current || sample.Time - firstTime < SECTION_SECONDS) continue;

                // Retrospectively start on the next beat shared by both subdivisions.
                double grid = sync.Resolution / (double)Math.Min(1f, Math.Min(current, candidate));
                uint tick = (uint)(Math.Ceiling(firstTick / grid) * grid);
                plan._changes.Add((tick, candidate));
                current = candidate;
            }
            return plan;
        }

        private static bool Fits(double seconds) => seconds >= TARGET_SECONDS / 2 && seconds <= MAX_SECONDS;

        public float PulsesPerQuarter(DrumOpenHatPulseCadence mode, uint tick)
        {
            if (mode == DrumOpenHatPulseCadence.Quarter) return 1f;
            if (mode == DrumOpenHatPulseCadence.Eighth) return 2f;
            return AutoPulsesPerQuarter(tick);
        }

        public float AutoPulsesPerQuarter(uint tick)
        {
            if (_changes.Count == 0) return _songRate;
            int index = _changes.LowerBound(tick, ((uint Tick, float Rate) entry, uint at) => entry.Tick.CompareTo(at), before: true);
            return index >= 0 ? _changes[index].Rate : _songRate;
        }
    }
}
