using System;
using UnityEditor;
using UnityEngine;

namespace Terrarium.EditorTools
{
    /// <summary>Dependency-free smoke checks for the daily scheduler. Also callable with
    /// Unity -batchmode -executeMethod Terrarium.EditorTools.SeasonDayClockChecks.Run.</summary>
    public static class SeasonDayClockChecks
    {
        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static int DrainFrame(ref float pending, float length)
        {
            int count = 0;
            while (count < SeasonDayClock.MaxDaysPerFrame &&
                   SeasonDayClock.TryConsume(ref pending, length)) count++;
            return count;
        }

        [MenuItem("Terrarium/Diagnostics/Check Season Day Clock")]
        public static void Run()
        {
            float pending = 0.5f;
            Require(DrainFrame(ref pending, 1f) == 0 && pending == 0.5f,
                "Sub-day time must be retained.");
            pending += 0.5f;
            Require(DrainFrame(ref pending, 1f) == 1 && pending == 0f,
                "A completed day must execute exactly once.");
            pending = 40.5f;
            Require(DrainFrame(ref pending, 1f) == 40 && pending == 0.5f,
                "Exactly reaching the frame cap must not discard the remainder.");
            pending = 105.25f;
            Require(DrainFrame(ref pending, 1f) == 40 && pending == 65.25f,
                "Overdue days must remain queued.");
            Require(DrainFrame(ref pending, 1f) == 40 && pending == 25.25f,
                "Backlog must continue draining across frames.");
            Require(DrainFrame(ref pending, 1f) == 25 && pending == 0.25f,
                "All 105 days must execute, preserving fractional time.");
            Require(DrainFrame(ref pending, 0f) == 0 && pending == 0.25f,
                "Invalid day lengths must not advance the clock.");
            Debug.Log("Terrarium season-day clock checks passed.");
        }
    }
}
