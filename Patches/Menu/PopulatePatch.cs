/*
 * Seralyth Menu  Patches/Menu/PopulatePatch.cs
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
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Seralyth.Patches.Menu
{
    // FriendCard.Populate now has two overloads, Populate(Friend) and Populate(Friend, bool), so naming the method alone
    // made Harmony fail with "Ambiguous match" and this patch never applied. Both are patched; the postfix is safe to run
    // twice if one calls the other.
    [HarmonyPatch]
    public class PopulatePatch
    {
        public static bool enabled;

        private static IEnumerable<MethodBase> TargetMethods() =>
            typeof(FriendCard).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(method => method.Name == nameof(FriendCard.Populate));

        public static void Postfix(FriendCard __instance, FriendBackendController.Friend friend)
        {
            // Offline friends have no room, and RoomId[0] would throw
            if (enabled && friend?.Presence != null && !string.IsNullOrEmpty(friend.Presence.RoomId))
            {
                bool custom = friend.Presence.RoomId[0] == '@';

                __instance.SetRoom((custom ? friend.Presence.RoomId[1..] : friend.Presence.RoomId).ToUpper());
                __instance.SetZone((custom ? "CUSTOM" : friend.Presence.Zone).ToUpper());
                __instance.joinable = true;

                __instance.UpdateComponentStates();
            }
        }
    }
}
