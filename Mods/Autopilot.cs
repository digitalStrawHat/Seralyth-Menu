/*
 * Seralyth Menu  Mods/Autopilot.cs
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

using GorillaLocomotion;
using Photon.Pun;
using Seralyth.Extensions;
using Seralyth.Managers;
using Seralyth.Menu;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static Seralyth.Menu.Main;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Seralyth.Mods
{
    /// <summary>
    /// Walks your own gorilla through a queue of goals. Movement comes from animating your hands the same way
    /// Auto Walk does, so the game's normal arm locomotion does the actual moving.
    /// Only runs outside of rooms or in private rooms; automating a player in public lobbies counts as botting.
    /// </summary>
    public static class Autopilot
    {
        public enum GoalStatus { Running, Succeeded, Failed }

        public abstract class Goal
        {
            public abstract string Name { get; }
            public virtual void Start() { }
            public abstract GoalStatus Update();
        }

        public class GoToPointGoal : Goal
        {
            private readonly Vector3 point;
            private readonly string label;

            public GoToPointGoal(Vector3 point, string label)
            {
                this.point = point;
                this.label = label;
            }

            public override string Name => $"Go to {label}";

            public override GoalStatus Update() =>
                MoveTowards(point) ? GoalStatus.Succeeded : GoalStatus.Running;
        }

        public class PatrolGoal : Goal
        {
            private readonly Vector3[] points;
            private readonly int loops;
            private int index;
            private int completedLoops;

            public PatrolGoal(Vector3[] points, int loops)
            {
                this.points = points;
                this.loops = loops;
            }

            public override string Name => $"Patrol {points.Length} waypoints ({loops}x)";

            public override GoalStatus Update()
            {
                if (points.Length == 0)
                    return GoalStatus.Failed;

                if (!MoveTowards(points[index]))
                    return GoalStatus.Running;

                index++;
                if (index < points.Length)
                    return GoalStatus.Running;

                index = 0;
                completedLoops++;
                return completedLoops >= loops ? GoalStatus.Succeeded : GoalStatus.Running;
            }
        }

        public class FollowPlayerGoal : Goal
        {
            private readonly float duration;
            private readonly float followDistance;
            private VRRig target;
            private float endTime;

            public FollowPlayerGoal(float duration, float followDistance = 2.5f)
            {
                this.duration = duration;
                this.followDistance = followDistance;
            }

            public override string Name => target == null ? $"Follow nearest player ({duration:0}s)" : $"Follow {target.GetName()} ({duration:0}s)";

            public override void Start()
            {
                target = VRRigCache.ActiveRigs.Where(rig => rig != null && !rig.isLocal)
                    .OrderBy(rig => Vector3.Distance(rig.transform.position, BodyPosition))
                    .FirstOrDefault();
                endTime = Time.time + duration;
            }

            public override GoalStatus Update()
            {
                if (target == null || !target.Active())
                    return GoalStatus.Failed;

                if (Time.time > endTime)
                    return GoalStatus.Succeeded;

                if (Flat(target.transform.position - BodyPosition).magnitude > followDistance)
                    MoveTowards(target.transform.position, followDistance);
                else
                {
                    // Standing next to the target isn't being stuck
                    StopMoving();
                    ResetStuck();
                }

                return GoalStatus.Running;
            }
        }

        public class WanderGoal : Goal
        {
            private readonly float duration;
            private readonly float radius;
            private Vector3 center;
            private Vector3 currentPoint;
            private float endTime;

            public WanderGoal(float duration, float radius = 8f)
            {
                this.duration = duration;
                this.radius = radius;
            }

            public override string Name => $"Wander ({duration:0}s)";

            public override void Start()
            {
                center = BodyPosition;
                endTime = Time.time + duration;
                currentPoint = PickPoint();
            }

            public override GoalStatus Update()
            {
                if (Time.time > endTime)
                    return GoalStatus.Succeeded;

                // Pick a new point on arrival, or if the current one turned out to be unreachable
                if (MoveTowards(currentPoint) || IsStuckOnCurrentTarget)
                {
                    currentPoint = PickPoint();
                    ResetStuck();
                }

                return GoalStatus.Running;
            }

            private Vector3 PickPoint()
            {
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    Vector2 offset = Random.insideUnitCircle * radius;
                    Vector3 above = center + new Vector3(offset.x, 3f, offset.y);
                    if (Physics.Raycast(above, Vector3.down, out RaycastHit hit, 8f, GTPlayer.Instance.locomotionEnabledLayers))
                        return hit.point;
                }

                return center;
            }
        }

        public class WaitGoal : Goal
        {
            private readonly float duration;
            private float endTime;

            public WaitGoal(float duration) =>
                this.duration = duration;

            public override string Name => $"Wait ({duration:0}s)";

            public override void Start() =>
                endTime = Time.time + duration;

            public override GoalStatus Update()
            {
                StopMoving();
                return Time.time > endTime ? GoalStatus.Succeeded : GoalStatus.Running;
            }
        }

        public static readonly List<Goal> goals = new List<Goal>();
        public static readonly List<Vector3> waypoints = new List<Vector3>();
        public static bool loopGoals;
        public static bool showTarget = true;

        private static readonly List<Goal> completedGoals = new List<Goal>();
        private static Goal currentGoal;
        private static Vector3 home;
        private static GameObject targetMarker;

        private const float ArriveDistance = 1.2f;

        private static Vector3 BodyPosition => GorillaTagger.Instance.bodyCollider.transform.position;
        private static Vector3 Flat(Vector3 vector) => new Vector3(vector.x, 0f, vector.z);

        #region Menu actions
        public static void Enable()
        {
            if (!IsAllowedHere())
            {
                NotifyBlocked();
                Toggle("Autopilot");
                return;
            }

            AutopilotMemory.EnsureLoaded();
            home = BodyPosition;
            completedGoals.Clear();
            currentGoal = null;
            ResetStuck();
            ResetBreadcrumb();
            ClearPlan();
            lastHandContactTime = Time.time;
            Notify(goals.Count == 0 ? "Enabled with no goals. Add some from this page." : $"Enabled with {goals.Count} goal{(goals.Count == 1 ? "" : "s")}.");
        }

        public static void Disable()
        {
            currentGoal = null;
            StopMoving();
            ClearPlan();
            AutopilotMemory.Save();
            HideHandContacts();

            if (targetMarker != null)
                Object.Destroy(targetMarker);
        }

        /// <summary>While enabled (and the autopilot is off), routes you walk yourself are learned too.</summary>
        public static void LearnFromWalking()
        {
            if (Buttons.GetIndex("Autopilot").enabled)
                return;

            RecordBreadcrumb();
            AutopilotMemory.AutoSave();
        }

        public static void StopLearningFromWalking() =>
            AutopilotMemory.Save();

        public static void ShowMemoryInfo()
        {
            AutopilotMemory.EnsureLoaded();
            int tunedAreas = AutopilotMemory.gaits.Keys.Count(key => key != AutopilotMemory.GlobalGaitKey);
            string bestSpeed = AutopilotMemory.gaits.TryGetValue(AutopilotMemory.GlobalGaitKey, out AutopilotMemory.GaitRecord best) ? $", best walking speed {best.score:0.0} m/s" : "";
            string contacts = walkingTime > 1f ? $" Hands touched down {handPlants} times this session ({handPlants / walkingTime:0.0} per second of walking)." : "";
            Notify($"Knows {AutopilotMemory.nodes.Count} places, {AutopilotMemory.EdgeCount} connections and {AutopilotMemory.hazards.Count} trouble spots. Walking style tuned in {tunedAreas} areas ({AutopilotGait.Improvements} improvements this session{bestSpeed}).{contacts}");
        }

        public static void ForgetMemory()
        {
            AutopilotMemory.Forget();
            ClearPlan();
            Notify("Forgot everything it learned.");
        }

        private static readonly List<GameObject> mapMarkers = new List<GameObject>();
        private static float nextMapRefresh;
        private const int MaxMapMarkers = 150;

        /// <summary>Shows nearby learned places: green where routes have worked, red at trouble spots.</summary>
        public static void ShowLearnedMap()
        {
            if (Time.time < nextMapRefresh)
                return;

            nextMapRefresh = Time.time + 1f;
            AutopilotMemory.EnsureLoaded();

            List<Vector3> nearbyNodes = AutopilotMemory.nodes
                .Select(node => node.position)
                .Where(position => Vector3.Distance(position, BodyPosition) < 25f)
                .OrderBy(position => Vector3.Distance(position, BodyPosition))
                .Take(MaxMapMarkers)
                .ToList();

            List<AutopilotMemory.Hazard> nearbyHazards = AutopilotMemory.hazards
                .Where(hazard => Vector3.Distance(hazard.position, BodyPosition) < 25f)
                .Take(MaxMapMarkers - nearbyNodes.Count)
                .ToList();

            int needed = nearbyNodes.Count + nearbyHazards.Count;
            while (mapMarkers.Count < needed)
            {
                GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.Destroy(marker.GetComponent<Collider>());
                mapMarkers.Add(marker);
            }

            for (int i = 0; i < mapMarkers.Count; i++)
            {
                GameObject marker = mapMarkers[i];
                marker.SetActive(i < needed);
                if (i >= needed)
                    continue;

                if (i < nearbyNodes.Count)
                {
                    marker.transform.position = nearbyNodes[i];
                    marker.transform.localScale = Vector3.one * 0.12f;
                    marker.GetComponent<Renderer>().material.color = Color.green;
                }
                else
                {
                    AutopilotMemory.Hazard hazard = nearbyHazards[i - nearbyNodes.Count];
                    marker.transform.position = hazard.position;
                    marker.transform.localScale = Vector3.one * (0.15f + hazard.strength * 0.05f);
                    marker.GetComponent<Renderer>().material.color = Color.red;
                }
            }
        }

        public static void HideLearnedMap()
        {
            foreach (GameObject marker in mapMarkers)
                Object.Destroy(marker);
            mapMarkers.Clear();
            nextMapRefresh = 0f;
        }

        public static void AddWaypoint()
        {
            waypoints.Add(BodyPosition);
            Notify($"Saved waypoint {waypoints.Count}.");
        }

        public static void ClearWaypoints()
        {
            waypoints.Clear();
            Notify("Cleared waypoints.");
        }

        public static void AddGoal(Goal goal)
        {
            goals.Add(goal);
            Notify($"Queued: {goal.Name} ({goals.Count} in queue)");
        }

        public static void AddGoToLastWaypoint()
        {
            if (waypoints.Count == 0)
            {
                Notify("Save a waypoint first.");
                return;
            }

            AddGoal(new GoToPointGoal(waypoints[^1], $"waypoint {waypoints.Count}"));
        }

        public static void AddPatrol()
        {
            if (waypoints.Count < 2)
            {
                Notify("Save at least 2 waypoints first.");
                return;
            }

            AddGoal(new PatrolGoal(waypoints.ToArray(), 3));
        }

        public static void AddReturnHome() =>
            AddGoal(new GoToPointGoal(home == Vector3.zero ? BodyPosition : home, "home"));

        public static void ClearGoals()
        {
            goals.Clear();
            completedGoals.Clear();
            currentGoal = null;
            StopMoving();
            Notify("Cleared all goals.");
        }
        #endregion

        public static void Update()
        {
            if (!IsAllowedHere())
            {
                NotifyBlocked();
                Toggle("Autopilot");
                return;
            }

            RecordBreadcrumb();
            AutopilotMemory.AutoSave();
            UpdateHandContact();

            if (currentGoal == null)
            {
                if (goals.Count == 0 && loopGoals && completedGoals.Count > 0)
                {
                    goals.AddRange(completedGoals);
                    completedGoals.Clear();
                }

                if (goals.Count == 0)
                {
                    StopMoving();
                    return;
                }

                currentGoal = goals[0];
                goals.RemoveAt(0);
                ResetStuck();
                ClearPlan();
                warnedNoHandContact = false;
                lastHandContactTime = Time.time;
                currentGoal.Start();
                Notify($"Starting: {currentGoal.Name}");
            }

            GoalStatus status = currentGoal.Update();

            // A goal that never makes progress is given up on so the rest of the queue can run
            if (status == GoalStatus.Running && stuckTime > GiveUpAfter)
            {
                // Remember that the route it was trying here doesn't work
                if (planStep != null)
                    AutopilotMemory.RecordFailedConnection(planFrom, planStep.Value);
                status = GoalStatus.Failed;
            }

            if (status == GoalStatus.Running)
                return;

            Notify(status == GoalStatus.Succeeded ? $"Finished: {currentGoal.Name}" : $"Couldn't complete: {currentGoal.Name}");
            completedGoals.Add(currentGoal);
            currentGoal = null;
            StopMoving();

            if (goals.Count == 0 && !loopGoals)
                Notify("All goals done.");
        }

        #region Movement
        private static Vector3 lastProgressPosition;
        private static float lastProgressTime;
        private static float stuckTime;
        private static bool hazardRecordedThisStuck;
        private const float GiveUpAfter = 8f;

        private static bool IsStuckOnCurrentTarget => stuckTime > 3f;

        private static void ResetStuck()
        {
            lastProgressPosition = BodyPosition;
            lastProgressTime = Time.time;
            stuckTime = 0f;
            hazardRecordedThisStuck = false;
            activeStrategy = null;
        }

        /// <summary>Walks toward a point, using learned routes when the way isn't clear. Returns true once within <paramref name="arriveDistance"/>.</summary>
        private static bool MoveTowards(Vector3 point, float arriveDistance = ArriveDistance)
        {
            Vector3 toFinal = point - BodyPosition;

            if (Flat(toFinal).magnitude <= arriveDistance && Mathf.Abs(toFinal.y) < 2.5f)
            {
                StopMoving();
                ResetStuck();
                ClearPlan();
                return true;
            }

            if (Vector3.Distance(planTarget, point) > 2f || Time.time > nextReplanTime)
                Replan(point);

            Vector3 next = point;
            if (plan != null && plan.Count > 0)
            {
                // Skip route points that have already been reached
                while (plan.Count > 1 && Flat(plan[0] - BodyPosition).magnitude <= ArriveDistance)
                {
                    planFrom = plan[0];
                    plan.RemoveAt(0);
                }

                next = plan[0];
            }

            UpdateTargetMarker(next);

            Vector3 desired = Flat(next - BodyPosition).normalized;
            Vector3 steered = desired + Flat(AutopilotMemory.HazardAvoidance(BodyPosition)) * 0.5f;
            if (steered.sqrMagnitude > 0.01f)
                desired = steered.normalized;

            Vector3 avoided = AvoidObstacles(desired);
            Vector3 direction = ApplyStrategy(avoided);
            UpdateStuck();

            // Slow down near the target so it doesn't overshoot
            float strength = Mathf.Clamp01(Flat(toFinal).magnitude / 3f + 0.35f);

            // Only score walking styles during ordinary full-speed walking toward the goal
            bool walkingNormally = activeStrategy == null && stuckTime < 1f && strength >= 1f && Vector3.Dot(avoided, desired) > 0.9f;
            AutopilotGait.Tick(BodyPosition, desired, walkingNormally);

            AnimateHands(direction * strength);
            walkingTime += Time.deltaTime;
            CheckHandsReachGround();
            return false;
        }

        private static void StopMoving()
        {
            AutopilotGait.AbortTrial();

            if (targetMarker != null)
                targetMarker.SetActive(false);
        }

        /// <summary>Auto Walk's hand motion, driven by a world-space direction and the walking style learned for this area.</summary>
        private static void AnimateHands(Vector3 worldDirection)
        {
            Transform body = GorillaTagger.Instance.bodyCollider.transform;
            Vector2 joy = new Vector2(Vector3.Dot(worldDirection, Flat(body.right).normalized), Vector3.Dot(worldDirection, Flat(body.forward).normalized));

            float[] gait = AutopilotGait.Current;
            float reach = gait[AutopilotGait.ArmReach];
            float height = gait[AutopilotGait.HandHeight];
            float lift = gait[AutopilotGait.SwingLift];
            float spread = gait[AutopilotGait.HandSpread];

            // Advance the swing by elapsed time rather than Time.time so changing speed doesn't make the hands jump
            swingPhase += Time.deltaTime * gait[AutopilotGait.SwingSpeed];

            GorillaTagger.Instance.leftHandTransform.position = body.position + body.forward * (Mathf.Sin(swingPhase) * (joy.y * reach)) + body.right * (Mathf.Sin(swingPhase) * (joy.x * reach) - spread) + new Vector3(0f, height + Mathf.Cos(swingPhase) * lift, 0f);
            GorillaTagger.Instance.rightHandTransform.position = body.position + body.forward * (-Mathf.Sin(swingPhase) * (joy.y * reach)) + body.right * (-Mathf.Sin(swingPhase) * (joy.x * reach) + spread) + new Vector3(0f, height + Mathf.Cos(swingPhase) * -lift, 0f);
        }

        private static float swingPhase;

        /// <summary>If something is directly ahead, steer toward the most open nearby direction.</summary>
        private static Vector3 AvoidObstacles(Vector3 direction)
        {
            Vector3 origin = BodyPosition;
            int layers = GTPlayer.Instance.locomotionEnabledLayers;

            if (!Physics.Raycast(origin, direction, 1.5f, layers))
                return direction;

            foreach (float angle in new[] { 35f, -35f, 70f, -70f, 110f, -110f })
            {
                Vector3 candidate = Quaternion.Euler(0f, angle, 0f) * direction;
                if (!Physics.Raycast(origin, candidate, 1.5f, layers))
                    return candidate;
            }

            return direction;
        }

        private static bool IsGrounded =>
            Physics.Raycast(BodyPosition, Vector3.down, 1.2f, GTPlayer.Instance.locomotionEnabledLayers);

        /// <summary>Tracks progress, and when the gorilla stops moving, remembers the spot and tries a way out.</summary>
        private static void UpdateStuck()
        {
            if (Vector3.Distance(BodyPosition, lastProgressPosition) > 0.5f)
            {
                lastProgressPosition = BodyPosition;
                lastProgressTime = Time.time;
                stuckTime = 0f;
                hazardRecordedThisStuck = false;
                AutopilotMemory.PassedSafely(BodyPosition);
                return;
            }

            stuckTime = Time.time - lastProgressTime;

            if (stuckTime > 1.5f && activeStrategy == null && Time.time > nextStrategyTime)
            {
                if (!hazardRecordedThisStuck)
                {
                    AutopilotMemory.AddHazard(BodyPosition);
                    hazardRecordedThisStuck = true;
                }

                StartStrategy(AutopilotMemory.ChooseStrategy(BodyPosition));
            }
        }
        #endregion

        #region Learning
        private static List<Vector3> plan;
        private static Vector3 planTarget = Vector3.one * float.MaxValue;
        private static Vector3 planFrom;
        private static float nextReplanTime;

        private static Vector3? planStep => plan != null && plan.Count > 0 ? plan[0] : (Vector3?)null;

        private static void ClearPlan()
        {
            plan = null;
            planTarget = Vector3.one * float.MaxValue;
            nextReplanTime = 0f;
        }

        /// <summary>Walks straight there when the way looks clear, otherwise follows a learned route if one exists.</summary>
        private static void Replan(Vector3 point)
        {
            planTarget = point;
            planFrom = BodyPosition;
            nextReplanTime = Time.time + 3f;

            bool directLooksClear = Flat(point - BodyPosition).magnitude < 25f
                && !Physics.Linecast(BodyPosition, point + Vector3.up * 0.8f, GTPlayer.Instance.locomotionEnabledLayers);

            plan = directLooksClear ? null : AutopilotMemory.FindPath(BodyPosition, point);
        }

        // Unstick strategies, chosen by what has worked before at this spot
        private static AutopilotMemory.Strategy? activeStrategy;
        private static float strategyEndTime;
        private static float strategyJudgeTime;
        private static float nextStrategyTime;
        private static Vector3 strategyStartPosition;
        private static bool strategyHopped;

        private static void StartStrategy(AutopilotMemory.Strategy strategy)
        {
            activeStrategy = strategy;
            strategyStartPosition = BodyPosition;
            strategyHopped = false;
            strategyEndTime = Time.time + (strategy == AutopilotMemory.Strategy.BackUp ? 0.8f : 1.2f);
            strategyJudgeTime = strategyEndTime + 1f;
            nextStrategyTime = strategyJudgeTime;
        }

        private static Vector3 ApplyStrategy(Vector3 direction)
        {
            if (activeStrategy == null)
                return direction;

            if (Time.time < strategyEndTime)
            {
                switch (activeStrategy.Value)
                {
                    case AutopilotMemory.Strategy.Hop:
                        if (!strategyHopped && IsGrounded)
                        {
                            // A normal-sized jump, well under the game's own jump speed limit
                            strategyHopped = true;
                            GorillaTagger.Instance.rigidbody.linearVelocity = direction * 2.5f + Vector3.up * 4.5f;
                        }
                        return direction;
                    case AutopilotMemory.Strategy.DetourLeft:
                        return Quaternion.Euler(0f, -75f, 0f) * direction;
                    case AutopilotMemory.Strategy.DetourRight:
                        return Quaternion.Euler(0f, 75f, 0f) * direction;
                    case AutopilotMemory.Strategy.BackUp:
                        return -direction;
                }
            }

            // Give the strategy a moment to play out, then score it
            if (Time.time >= strategyJudgeTime)
            {
                bool worked = Vector3.Distance(BodyPosition, strategyStartPosition) > 1.2f;
                AutopilotMemory.RecordStrategy(strategyStartPosition, activeStrategy.Value, worked);
                activeStrategy = null;
            }

            return direction;
        }

        // Every stretch walked successfully becomes part of the route graph
        private static Vector3? lastBreadcrumb;

        private static void ResetBreadcrumb() =>
            lastBreadcrumb = null;

        private static void RecordBreadcrumb()
        {
            Vector3 position = BodyPosition;
            if (lastBreadcrumb == null)
            {
                lastBreadcrumb = position;
                return;
            }

            float distance = Vector3.Distance(position, lastBreadcrumb.Value);

            // Teleports and flying aren't routes that can be walked again
            if (distance > 6f || GorillaTagger.Instance.rigidbody.linearVelocity.magnitude > 12f)
            {
                lastBreadcrumb = position;
                return;
            }

            // Wait until landing before recording a jump
            if (distance < 2f || !IsGrounded)
                return;

            AutopilotMemory.RecordTraversal(lastBreadcrumb.Value, position, true);
            lastBreadcrumb = position;
        }
        #endregion

        private static void UpdateTargetMarker(Vector3 point)
        {
            if (!showTarget)
            {
                if (targetMarker != null)
                    targetMarker.SetActive(false);
                return;
            }

            if (targetMarker == null)
            {
                targetMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.Destroy(targetMarker.GetComponent<Collider>());
                targetMarker.transform.localScale = Vector3.one * 0.25f;
                targetMarker.GetComponent<Renderer>().material.color = new Color(0.6f, 0.3f, 1f);
            }

            targetMarker.SetActive(true);
            targetMarker.transform.position = point;
        }

        #region Hand contact
        public static bool showHandContacts;

        private static bool leftWasTouching;
        private static bool rightWasTouching;
        private static float lastHandContactTime;
        private static int handPlants;
        private static float walkingTime;
        private static bool warnedNoHandContact;

        private static readonly List<(GameObject marker, float hideTime)> contactMarkers = new List<(GameObject, float)>();
        private const int MaxContactMarkers = 12;

        /// <summary>Uses the game's own hand collision state to tell when each hand actually lands on a surface.</summary>
        private static void UpdateHandContact()
        {
            bool left = GTPlayer.Instance.IsHandTouching(true);
            bool right = GTPlayer.Instance.IsHandTouching(false);

            if (left && !leftWasTouching)
                OnHandPlant(GTPlayer.Instance.LeftHand.hitPoint, GorillaTagger.Instance.leftHandTransform.position, Color.green);
            if (right && !rightWasTouching)
                OnHandPlant(GTPlayer.Instance.RightHand.hitPoint, GorillaTagger.Instance.rightHandTransform.position, Color.cyan);

            if (left || right)
                lastHandContactTime = Time.time;

            leftWasTouching = left;
            rightWasTouching = right;

            HideOldContactMarkers();
        }

        private static void OnHandPlant(Vector3 hitPoint, Vector3 fallback, Color color)
        {
            handPlants++;
            AutopilotGait.RegisterHandPlant();

            if (showHandContacts)
                ShowContactMarker(hitPoint == Vector3.zero ? fallback : hitPoint, color);
        }

        /// <summary>Warns once per goal if the hands have been swinging for a while without touching anything.</summary>
        private static void CheckHandsReachGround()
        {
            if (warnedNoHandContact || Time.time - lastHandContactTime < 3f || activeStrategy != null)
                return;

            warnedNoHandContact = true;
            Notify("Hands haven't touched the ground for 3 seconds. The walking style may be too high, or it's walking on something the hands can't reach.");
        }

        private static void ShowContactMarker(Vector3 position, Color color)
        {
            GameObject marker;
            if (contactMarkers.Count < MaxContactMarkers)
            {
                marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.Destroy(marker.GetComponent<Collider>());
                marker.transform.localScale = Vector3.one * 0.08f;
            }
            else
            {
                // Reuse the oldest marker
                marker = contactMarkers[0].marker;
                contactMarkers.RemoveAt(0);
            }

            marker.SetActive(true);
            marker.transform.position = position;
            marker.GetComponent<Renderer>().material.color = color;
            contactMarkers.Add((marker, Time.time + 0.6f));
        }

        private static void HideOldContactMarkers()
        {
            foreach ((GameObject marker, float hideTime) in contactMarkers)
                if (marker != null && marker.activeSelf && Time.time > hideTime)
                    marker.SetActive(false);
        }

        public static void HideHandContacts()
        {
            foreach ((GameObject marker, float _) in contactMarkers)
                if (marker != null)
                    Object.Destroy(marker);
            contactMarkers.Clear();
        }
        #endregion

        private static bool IsAllowedHere() =>
            !PhotonNetwork.InRoom || NetworkSystem.Instance.SessionIsPrivate;

        private static void NotifyBlocked() =>
            Notify("Only works in private rooms or when not in a room. Turning off.");

        private static void Notify(string message) =>
            NotificationManager.SendNotification($"<color=grey>[</color><color=purple>AUTOPILOT</color><color=grey>]</color> {message}");
    }
}
