/*
 * Seralyth Menu  Mods/AutopilotMemory.cs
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

using Seralyth.Managers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Valve.Newtonsoft.Json;
using Random = UnityEngine.Random;

namespace Seralyth.Mods
{
    /// <summary>
    /// What the autopilot has learned, saved between sessions:
    /// - a graph of places it (or you) have walked, with success/failure counts per connection, used for route planning
    /// - hazards: spots where it got stuck, which it steers away from
    /// - which unstick strategy worked best in each area
    /// Gorilla Tag maps sit in one shared world space, so one memory file covers every map. Custom maps are the
    /// exception: they all load at the same position, so what's learned in one custom map applies to all of them.
    /// </summary>
    public static class AutopilotMemory
    {
        public class Edge
        {
            public int to;
            public float length;
            public int successes;
            public int failures;

            /// <summary>Unproven connections (only ever walked the other way) and unreliable ones cost more.</summary>
            public float Cost => length * (successes == 0 && failures == 0 ? 1.5f : 1f) * (1f + 3f * failures / (successes + failures + 1f));

            /// <summary>Consistently failing connections are skipped entirely until they succeed again.</summary>
            public bool Blocked => failures >= 3 && failures > successes * 2;
        }

        public class Node
        {
            public Vector3 position;
            public readonly Dictionary<int, Edge> edges = new Dictionary<int, Edge>();
        }

        public class Hazard
        {
            public Vector3 position;
            public float strength;
        }

        public enum Strategy { Hop, DetourLeft, DetourRight, BackUp }
        private static readonly int StrategyCount = Enum.GetValues(typeof(Strategy)).Length;

        /// <summary>The best walking style found for an area, and how fast it moved (metres per second toward the goal).</summary>
        public class GaitRecord
        {
            public float[] parameters;
            public float score;
            public int trials;
        }

        /// <summary>Key for the gait used in areas that haven't been tuned yet.</summary>
        public const long GlobalGaitKey = long.MinValue;
        public static readonly Dictionary<long, GaitRecord> gaits = new Dictionary<long, GaitRecord>();

        public static readonly List<Node> nodes = new List<Node>();
        public static readonly List<Hazard> hazards = new List<Hazard>();
        private static readonly Dictionary<long, int[]> strategyAttempts = new Dictionary<long, int[]>();
        private static readonly Dictionary<long, int[]> strategySuccesses = new Dictionary<long, int[]>();

        private const float NodeMergeDistance = 1.5f;
        private const float NodeSearchDistance = 4f;
        private const int MaxNodes = 4000;
        private const float HazardRadius = 3f;
        private const float StrategyCellSize = 3f;
        private const float ExploreChance = 0.2f;

        private static bool loaded;
        private static bool dirty;
        private static float nextAutoSave;

        private static string FilePath => $"{PluginInfo.BaseDirectory}/Autopilot/Memory.json";

        public static int EdgeCount
        {
            get
            {
                int count = 0;
                foreach (Node node in nodes)
                    count += node.edges.Count;
                return count;
            }
        }

        #region Route graph
        /// <summary>Records that the gorilla moved from one spot to another, successfully or not.</summary>
        public static void RecordTraversal(Vector3 from, Vector3 to, bool success)
        {
            EnsureLoaded();

            int a = GetOrAddNode(from);
            int b = GetOrAddNode(to);
            if (a < 0 || b < 0 || a == b)
                return;

            Edge edge = GetOrAddEdge(a, b);
            if (success)
                edge.successes++;
            else
                edge.failures++;

            // Walking one way on fairly flat ground suggests the way back works too, but it stays unproven until tried
            if (success && Mathf.Abs(from.y - to.y) < 1f && !nodes[b].edges.ContainsKey(a))
                GetOrAddEdge(b, a);

            dirty = true;
        }

        /// <summary>Marks the connection the gorilla was trying to follow as failed, if one exists.</summary>
        public static void RecordFailedConnection(Vector3 from, Vector3 to)
        {
            EnsureLoaded();

            int a = FindNearestNode(from, NodeSearchDistance);
            int b = FindNearestNode(to, NodeSearchDistance);
            if (a < 0 || b < 0 || a == b || !nodes[a].edges.TryGetValue(b, out Edge edge))
                return;

            edge.failures++;
            dirty = true;
        }

        /// <summary>
        /// A* over learned connections. Returns the positions to walk through (ending at <paramref name="goal"/>),
        /// or null if the graph doesn't connect the two points.
        /// </summary>
        public static List<Vector3> FindPath(Vector3 start, Vector3 goal)
        {
            EnsureLoaded();

            int startNode = FindNearestNode(start, NodeSearchDistance);
            int goalNode = FindNearestNode(goal, NodeSearchDistance);
            if (startNode < 0 || goalNode < 0)
                return null;

            if (startNode == goalNode)
                return new List<Vector3> { goal };

            Dictionary<int, float> costSoFar = new Dictionary<int, float> { [startNode] = 0f };
            Dictionary<int, int> cameFrom = new Dictionary<int, int>();
            List<(int node, float priority)> open = new List<(int, float)> { (startNode, 0f) };
            HashSet<int> closed = new HashSet<int>();

            while (open.Count > 0)
            {
                // The graph is small enough that a linear scan beats maintaining a heap
                int best = 0;
                for (int i = 1; i < open.Count; i++)
                    if (open[i].priority < open[best].priority)
                        best = i;

                int current = open[best].node;
                open.RemoveAt(best);

                if (current == goalNode)
                    return BuildPath(cameFrom, current, goal);

                if (!closed.Add(current))
                    continue;

                foreach (KeyValuePair<int, Edge> pair in nodes[current].edges)
                {
                    if (pair.Value.Blocked || closed.Contains(pair.Key))
                        continue;

                    float newCost = costSoFar[current] + pair.Value.Cost + HazardCost(nodes[pair.Key].position);
                    if (costSoFar.TryGetValue(pair.Key, out float existing) && newCost >= existing)
                        continue;

                    costSoFar[pair.Key] = newCost;
                    cameFrom[pair.Key] = current;
                    open.Add((pair.Key, newCost + Vector3.Distance(nodes[pair.Key].position, nodes[goalNode].position)));
                }
            }

            return null;
        }

        private static List<Vector3> BuildPath(Dictionary<int, int> cameFrom, int current, Vector3 goal)
        {
            List<Vector3> path = new List<Vector3> { goal };
            while (cameFrom.TryGetValue(current, out int previous))
            {
                path.Insert(0, nodes[current].position);
                current = previous;
            }

            return path;
        }

        public static int FindNearestNode(Vector3 position, float maxDistance)
        {
            int nearest = -1;
            float nearestDistance = maxDistance;

            for (int i = 0; i < nodes.Count; i++)
            {
                float distance = Vector3.Distance(nodes[i].position, position);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = i;
                }
            }

            return nearest;
        }

        private static int GetOrAddNode(Vector3 position)
        {
            int existing = FindNearestNode(position, NodeMergeDistance);
            if (existing >= 0)
                return existing;

            if (nodes.Count >= MaxNodes)
                return -1;

            nodes.Add(new Node { position = position });
            return nodes.Count - 1;
        }

        private static Edge GetOrAddEdge(int from, int to)
        {
            if (!nodes[from].edges.TryGetValue(to, out Edge edge))
            {
                edge = new Edge { to = to, length = Vector3.Distance(nodes[from].position, nodes[to].position) };
                nodes[from].edges[to] = edge;
            }

            return edge;
        }
        #endregion

        #region Hazards
        /// <summary>Remembers a spot where the gorilla got stuck. Repeated trouble in the same place makes it stronger.</summary>
        public static void AddHazard(Vector3 position)
        {
            EnsureLoaded();

            foreach (Hazard hazard in hazards)
            {
                if (Vector3.Distance(hazard.position, position) < NodeMergeDistance)
                {
                    hazard.strength = Mathf.Min(hazard.strength + 1f, 5f);
                    dirty = true;
                    return;
                }
            }

            hazards.Add(new Hazard { position = position, strength = 1f });
            dirty = true;
        }

        /// <summary>Passing a hazard without trouble weakens it, so one-off problems are eventually forgotten.</summary>
        public static void PassedSafely(Vector3 position)
        {
            for (int i = hazards.Count - 1; i >= 0; i--)
            {
                if (Vector3.Distance(hazards[i].position, position) > NodeMergeDistance)
                    continue;

                hazards[i].strength -= 0.25f;
                if (hazards[i].strength <= 0f)
                    hazards.RemoveAt(i);
                dirty = true;
            }
        }

        /// <summary>A horizontal push away from nearby hazards, scaled by how bad they are.</summary>
        public static Vector3 HazardAvoidance(Vector3 position)
        {
            Vector3 push = Vector3.zero;
            foreach (Hazard hazard in hazards)
            {
                Vector3 away = position - hazard.position;
                away.y = 0f;
                float distance = away.magnitude;
                if (distance > HazardRadius || distance < 0.01f)
                    continue;

                push += away / distance * (hazard.strength * (1f - distance / HazardRadius));
            }

            return push;
        }

        private static float HazardCost(Vector3 position)
        {
            float cost = 0f;
            foreach (Hazard hazard in hazards)
            {
                float distance = Vector3.Distance(hazard.position, position);
                if (distance < HazardRadius)
                    cost += hazard.strength * 2f * (1f - distance / HazardRadius);
            }

            return cost;
        }
        #endregion

        #region Unstick strategies
        /// <summary>
        /// Picks how to get unstuck here: usually whatever has worked best in this area so far,
        /// but sometimes something else so better options can still be discovered.
        /// </summary>
        public static Strategy ChooseStrategy(Vector3 position)
        {
            EnsureLoaded();

            if (Random.value < ExploreChance)
                return (Strategy)Random.Range(0, StrategyCount);

            long cell = CellKey(position);
            strategyAttempts.TryGetValue(cell, out int[] attempts);
            strategySuccesses.TryGetValue(cell, out int[] successes);

            Strategy best = Strategy.Hop;
            float bestScore = -1f;
            for (int i = 0; i < StrategyCount; i++)
            {
                // Untried strategies start at 50% so each one gets a fair chance
                float score = ((successes?[i] ?? 0) + 1f) / ((attempts?[i] ?? 0) + 2f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = (Strategy)i;
                }
            }

            return best;
        }

        public static void RecordStrategy(Vector3 position, Strategy strategy, bool success)
        {
            long cell = CellKey(position);
            if (!strategyAttempts.TryGetValue(cell, out int[] attempts))
                strategyAttempts[cell] = attempts = new int[StrategyCount];
            if (!strategySuccesses.TryGetValue(cell, out int[] successes))
                strategySuccesses[cell] = successes = new int[StrategyCount];

            attempts[(int)strategy]++;
            if (success)
                successes[(int)strategy]++;
            dirty = true;
        }

        private static long CellKey(Vector3 position) =>
            CellKey(position, StrategyCellSize);

        public static long CellKey(Vector3 position, float cellSize)
        {
            long x = Mathf.FloorToInt(position.x / cellSize) & 0x1FFFFF;
            long y = Mathf.FloorToInt(position.y / cellSize) & 0x1FFFFF;
            long z = Mathf.FloorToInt(position.z / cellSize) & 0x1FFFFF;
            return (x << 42) | (y << 21) | z;
        }

        public static void MarkDirty() =>
            dirty = true;
        #endregion

        #region Saving
        private class SaveData
        {
            public int version = 1;
            public List<float[]> nodes = new List<float[]>();
            public List<float[]> edges = new List<float[]>(); // from, to, successes, failures
            public List<float[]> hazards = new List<float[]>(); // x, y, z, strength
            public Dictionary<string, int[][]> strategies = new Dictionary<string, int[][]>(); // cell -> [attempts, successes]
            public Dictionary<string, float[]> gaits = new Dictionary<string, float[]>(); // cell -> parameters..., score, trials
        }

        public static void EnsureLoaded()
        {
            if (loaded)
                return;

            loaded = true;
            try
            {
                if (!File.Exists(FilePath))
                    return;

                SaveData data = JsonConvert.DeserializeObject<SaveData>(File.ReadAllText(FilePath));
                if (data == null)
                    return;

                foreach (float[] node in data.nodes)
                    nodes.Add(new Node { position = new Vector3(node[0], node[1], node[2]) });

                foreach (float[] edge in data.edges)
                {
                    int from = (int)edge[0], to = (int)edge[1];
                    if (from < 0 || to < 0 || from >= nodes.Count || to >= nodes.Count)
                        continue;

                    Edge loadedEdge = GetOrAddEdge(from, to);
                    loadedEdge.successes = (int)edge[2];
                    loadedEdge.failures = (int)edge[3];
                }

                // Hazards fade a little each session so the gorilla retries places that may have been a fluke
                foreach (float[] hazard in data.hazards)
                {
                    float strength = hazard[3] * 0.8f;
                    if (strength > 0.2f)
                        hazards.Add(new Hazard { position = new Vector3(hazard[0], hazard[1], hazard[2]), strength = strength });
                }

                foreach (KeyValuePair<string, int[][]> pair in data.strategies)
                {
                    if (!long.TryParse(pair.Key, out long cell) || pair.Value.Length < 2 || pair.Value[0].Length != StrategyCount || pair.Value[1].Length != StrategyCount)
                        continue;

                    strategyAttempts[cell] = pair.Value[0];
                    strategySuccesses[cell] = pair.Value[1];
                }

                // Saves from before gait learning have no gaits entry
                if (data.gaits != null)
                {
                    foreach (KeyValuePair<string, float[]> pair in data.gaits)
                    {
                        if (!long.TryParse(pair.Key, out long cell) || pair.Value.Length != AutopilotGait.ParameterCount + 2)
                            continue;

                        gaits[cell] = new GaitRecord
                        {
                            parameters = AutopilotGait.Clamp(pair.Value.Take(AutopilotGait.ParameterCount).ToArray()),
                            score = pair.Value[AutopilotGait.ParameterCount],
                            trials = (int)pair.Value[AutopilotGait.ParameterCount + 1]
                        };
                    }
                }
            }
            catch (Exception e)
            {
                LogManager.LogError($"Could not load autopilot memory, starting fresh: {e.Message}");
                nodes.Clear();
                hazards.Clear();
                strategyAttempts.Clear();
                strategySuccesses.Clear();
                gaits.Clear();
            }
        }

        /// <summary>Saves at most once a minute while learning, so walking around doesn't hammer the disk.</summary>
        public static void AutoSave()
        {
            if (!dirty || Time.time < nextAutoSave)
                return;

            nextAutoSave = Time.time + 60f;
            Save();
        }

        public static void Save()
        {
            if (!loaded || !dirty)
                return;

            try
            {
                SaveData data = new SaveData();
                for (int i = 0; i < nodes.Count; i++)
                {
                    Vector3 position = nodes[i].position;
                    data.nodes.Add(new[] { position.x, position.y, position.z });

                    foreach (Edge edge in nodes[i].edges.Values)
                        data.edges.Add(new float[] { i, edge.to, edge.successes, edge.failures });
                }

                foreach (Hazard hazard in hazards)
                    data.hazards.Add(new[] { hazard.position.x, hazard.position.y, hazard.position.z, hazard.strength });

                foreach (KeyValuePair<long, int[]> pair in strategyAttempts)
                    data.strategies[pair.Key.ToString()] = new[] { pair.Value, strategySuccesses.TryGetValue(pair.Key, out int[] successes) ? successes : new int[StrategyCount] };

                foreach (KeyValuePair<long, GaitRecord> pair in gaits)
                    data.gaits[pair.Key.ToString()] = pair.Value.parameters.Concat(new[] { pair.Value.score, pair.Value.trials }).ToArray();

                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));

                // Write to a temporary file first so a crash mid-save can't corrupt what was already learned
                string tempPath = FilePath + ".tmp";
                File.WriteAllText(tempPath, JsonConvert.SerializeObject(data));
                if (File.Exists(FilePath))
                    File.Delete(FilePath);
                File.Move(tempPath, FilePath);

                dirty = false;
            }
            catch (Exception e)
            {
                LogManager.LogError($"Could not save autopilot memory: {e.Message}");
            }
        }

        public static void Forget()
        {
            EnsureLoaded();
            nodes.Clear();
            hazards.Clear();
            strategyAttempts.Clear();
            strategySuccesses.Clear();
            gaits.Clear();
            dirty = true;
            Save();
        }
        #endregion
    }
}
