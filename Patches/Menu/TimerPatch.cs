/*
 * Seralyth Menu  Patches/Menu/TimerPatch.cs
 * A community driven mod menu for Gorilla Tag with over 1000+ mods
 *
 * Copyright (C) 2026  Seralyth Software
 * https://github.com/Seralyth/Seralyth-Menu
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using HarmonyLib;
using UnityEngine;

namespace Seralyth.Patches.Menu
{
    [HarmonyPatch(typeof(GorillaTagger), nameof(GorillaTagger.LateUpdate))]
    public class TimerPatch
    {
        public static bool enabled;
        private static float oldDeltaTime;
        private static bool applied;

        public static void Prefix(GorillaTagger __instance)
        {
            applied = false;
            if (!enabled)
                return;

            // refreshRate is 0 with no headset (PC mode), which would make fixedDeltaTime Infinity
            float refreshRate = UnityEngine.XR.XRDevice.refreshRate;
            if (refreshRate <= 0f)
                return;

            oldDeltaTime = Time.fixedDeltaTime;
            __instance._framerateUpdated = true;
            Time.fixedDeltaTime = 1f / refreshRate;
            applied = true;
        }

        public static void Postfix(GorillaTagger __instance)
        {
            // Only restore what Prefix changed, even if the mod was toggled in between
            if (applied)
                Time.fixedDeltaTime = oldDeltaTime;
        }
    }
}