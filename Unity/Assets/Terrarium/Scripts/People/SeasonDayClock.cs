using System;

namespace Terrarium
{
    /// <summary>Work owed on the season clock. Scale seconds by 365 so a complete year
    /// gives exactly 365 days even when one day is a repeating fraction of a second.</summary>
    public struct SeasonDayClock
    {
        public const int MaxDaysPerFrame = 40;
        public const int DaysPerYear = 365;
        double scaledSeconds;
        public double PendingSeconds => scaledSeconds / DaysPerYear;
        public int ProcessedThisFrame { get; private set; }

        public void BeginFrame(double elapsedSeconds)
        {
            ProcessedThisFrame = 0;
            double total = scaledSeconds + elapsedSeconds * DaysPerYear;
            if (!(elapsedSeconds >= 0) || double.IsInfinity(total))
                throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
            scaledSeconds = total;
        }

        internal bool DueAfter(double elapsedSeconds, double yearSeconds) =>
            yearSeconds > 0 && scaledSeconds + elapsedSeconds * DaysPerYear >= yearSeconds;

        public bool TryConsume(double yearSeconds)
        {
            if (ProcessedThisFrame >= MaxDaysPerFrame || !(yearSeconds > 0) ||
                double.IsInfinity(yearSeconds) || scaledSeconds < yearSeconds) return false;
            double remaining = scaledSeconds - yearSeconds;
            if (remaining == scaledSeconds)
                throw new InvalidOperationException("Season clock cannot represent another day of progress.");
            scaledSeconds = remaining;
            ProcessedThisFrame++;
            return true;
        }

        // Older readers still see seconds in the original float. Older saves have zero correction.
        public void Capture(SaveRoot root)
        {
            root.dayAcc = (float)PendingSeconds;
            root.dayAccCorrection = scaledSeconds - (double)root.dayAcc * DaysPerYear;
        }

        public static SeasonDayClock Restore(SaveRoot root)
        {
            double scaled = (double)root.dayAcc * DaysPerYear + root.dayAccCorrection;
            if (!(scaled >= 0) || double.IsInfinity(scaled))
                throw new System.IO.InvalidDataException("Invalid saved season clock.");
            return new SeasonDayClock { scaledSeconds = scaled };
        }
    }
}
