namespace Terrarium
{
    /// <summary>Consumes completed season days without throwing away work when a frame runs out
    /// of its daily-update budget. Accumulated and day-length values are simulated seconds.</summary>
    public static class SeasonDayClock
    {
        public const int MaxDaysPerFrame = 40;

        public static bool TryConsume(ref float pendingSeconds, float secondsPerDay)
        {
            if (!(secondsPerDay > 0f) || float.IsInfinity(secondsPerDay) ||
                !(pendingSeconds >= secondsPerDay) || float.IsInfinity(pendingSeconds))
                return false;
            pendingSeconds -= secondsPerDay;
            return true;
        }
    }
}
