using System;
using System.Collections.Generic;

namespace YARG.Core.Engine.Drums
{
    internal sealed class FlamDynamics
    {
        private readonly struct PendingBonus
        {
            public readonly int Pad;
            public readonly double End;
            public readonly bool Ghost;
            public readonly float Threshold;
            public readonly int Points;
            public readonly int Multiplier;
            public readonly bool StarPower;
            public readonly int BandBonus;

            public PendingBonus(int pad, double end, bool ghost, float threshold, int points, DrumsStats stats)
            {
                Pad = pad;
                End = end;
                Ghost = ghost;
                Threshold = threshold;
                Points = points;
                Multiplier = stats.ScoreMultiplier;
                StarPower = stats.IsStarPowerActive;
                BandBonus = stats.BandBonusMultiplier;
            }
        }

        private readonly List<PendingBonus> _pending = new();
        private readonly DrumsStats _stats;
        private readonly Action<int, int, bool, int> _addScore;

        public FlamDynamics(DrumsStats stats, Action<int, int, bool, int> addScore)
        {
            _stats = stats;
            _addScore = addScore;
        }

        public void Reset() => _pending.Clear();

        public static bool CanFollowUpChangeBonus(bool ghost, bool firstMatched) =>
            ghost ? firstMatched : !firstMatched;

        public void Defer(int pad, double end, bool ghost, float threshold, int points)
        {
            _pending.Add(new PendingBonus(pad, end, ghost, threshold, points, _stats));
        }

        public void Expire(double time)
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (time > _pending[i].End)
                    Finish(i, null);
            }
        }

        public void FollowUp(int pad, ref float? hitVelocity, float? second)
        {
            if (hitVelocity is not float first || !second.HasValue) return;
            hitVelocity = Math.Max(first, second.Value);
            Resolve(pad, hitVelocity);
        }

        public void Resolve(int pad, float? velocity = null)
        {
            for (int i = 0; i < _pending.Count; i++)
            {
                if (_pending[i].Pad == pad)
                {
                    Finish(i, velocity);
                    return;
                }
            }
        }

        private void Finish(int index, float? velocity)
        {
            var bonus = _pending[index];
            _pending.RemoveAt(index);
            bool earned = bonus.Ghost
                ? !velocity.HasValue || velocity.Value < bonus.Threshold
                : velocity > 1 - bonus.Threshold;
            if (!earned) return;

            _addScore(bonus.Points, bonus.Multiplier, bonus.StarPower, bonus.BandBonus);
            _stats.DynamicsBonus += bonus.Points;
            if (bonus.Ghost) _stats.GhostsHit++;
            else _stats.AccentsHit++;
        }
    }
}
