/*
 * Seralyth Menu  Mods/AutopilotGait.cs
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

using UnityEngine;
using Random = UnityEngine.Random;

namespace Seralyth.Mods
{
    /// <summary>
    /// Tunes the autopilot's walking style by trial and error. Each area keeps its best-known style; while walking,
    /// short trials either measure that style or try a slightly changed one, and a change is only kept when it
    /// actually moves the gorilla toward its goal faster. New areas start from the best style found so far.
    /// </summary>
    public static class AutopilotGait
    {
        // Parameter order: arm reach, swing speed, hand height (relative to body), swing lift, hand spread
        public const int ParameterCount = 5;
        public const int ArmReach = 0, SwingSpeed = 1, HandHeight = 2, SwingLift = 3, HandSpread = 4;

        // Kept within what a person's arms can actually do; the game's own speed limits still apply on top of this
        private static readonly float[] Min = { 0.3f, 6f, -0.45f, 0.08f, 0.1f };
        private static readonly float[] Max = { 0.7f, 14f, -0.15f, 0.3f, 0.3f };
        private static readonly float[] Default = { 0.45f, 9f, -0.3f, 0.2f, 0.2f }; // Auto Walk's values

        private const float CellSize = 8f;
        private const float TrialLength = 3f;
        private const float ExploreChance = 0.35f;
        private const float MutationSize = 0.15f;
        private const float RequiredImprovement = 0.05f; // m/s, so random noise doesn't count as an improvement
        private const float MinPlantsPerSecond = 0.5f; // below this the hands aren't really pushing off the ground

        /// <summary>The walking style to use right now.</summary>
        public static float[] Current { get; private set; } = (float[])Default.Clone();

        /// <summary>How many times a better style has been found this session.</summary>
        public static int Improvements { get; private set; }

        private static bool trialRunning;
        private static bool trialIsCandidate;
        private static long trialCell;
        private static float[] trialParameters;
        private static float trialStartTime;
        private static float trialProgress;
        private static int trialPlants;
        private static Vector3 lastPosition;

        /// <summary>Called when a hand lands on a surface, so trials can tell real walking from sliding or drifting.</summary>
        public static void RegisterHandPlant()
        {
            if (trialRunning)
                trialPlants++;
        }

        public static float[] Clamp(float[] parameters)
        {
            for (int i = 0; i < ParameterCount; i++)
                parameters[i] = Mathf.Clamp(parameters[i], Min[i], Max[i]);
            return parameters;
        }

        /// <summary>
        /// Called every frame the autopilot walks. <paramref name="canMeasure"/> should be false whenever the
        /// gorilla isn't walking normally (escaping, stuck, slowing near a target), since that would skew the score.
        /// </summary>
        public static void Tick(Vector3 position, Vector3 desiredDirection, bool canMeasure)
        {
            if (!canMeasure)
            {
                AbortTrial();
                return;
            }

            if (!trialRunning)
                StartTrial(position);

            Vector3 moved = position - lastPosition;
            moved.y = 0f;
            trialProgress += Vector3.Dot(moved, desiredDirection);
            lastPosition = position;

            // Leaving the area mid-trial would compare styles across different ground
            if (AutopilotMemory.CellKey(position, CellSize) != trialCell)
            {
                AbortTrial();
                return;
            }

            if (Time.time - trialStartTime >= TrialLength)
                FinishTrial();
        }

        /// <summary>Stops the current trial without scoring it, and goes back to the best-known style.</summary>
        public static void AbortTrial()
        {
            if (!trialRunning)
                return;

            trialRunning = false;
            Current = (float[])GetRecord(trialCell).parameters.Clone();
        }

        private static void StartTrial(Vector3 position)
        {
            AutopilotMemory.EnsureLoaded();

            trialCell = AutopilotMemory.CellKey(position, CellSize);
            AutopilotMemory.GaitRecord record = GetRecord(trialCell);

            // Measure the current best at least once before trying to beat it
            trialIsCandidate = record.trials > 0 && Random.value < ExploreChance;
            trialParameters = trialIsCandidate ? Mutate(record.parameters) : (float[])record.parameters.Clone();

            Current = trialParameters;
            trialRunning = true;
            trialStartTime = Time.time;
            trialProgress = 0f;
            trialPlants = 0;
            lastPosition = position;
        }

        private static void FinishTrial()
        {
            trialRunning = false;
            float score = trialProgress / TrialLength;
            AutopilotMemory.GaitRecord record = GetOrCreateRecord(trialCell);

            // Movement without the hands hitting the ground (sliding down a slope, leftover hop momentum)
            // says nothing about the walking style, so the trial isn't counted
            if (trialPlants / TrialLength < MinPlantsPerSecond)
            {
                Current = (float[])record.parameters.Clone();
                return;
            }

            if (!trialIsCandidate)
            {
                // Smooth the baseline so one lucky or unlucky trial doesn't decide everything
                record.score = record.trials == 0 ? score : Mathf.Lerp(record.score, score, 0.3f);
                record.trials++;
            }
            else if (score > record.score + RequiredImprovement)
            {
                record.parameters = trialParameters;
                record.score = score;
                record.trials++;
                Improvements++;

                // A style that's great somewhere becomes the starting point for areas it hasn't learned yet
                AutopilotMemory.GaitRecord global = GetOrCreateRecord(AutopilotMemory.GlobalGaitKey);
                if (score > global.score)
                {
                    global.parameters = (float[])trialParameters.Clone();
                    global.score = score;
                    global.trials++;
                }
            }

            Current = (float[])record.parameters.Clone();
            AutopilotMemory.MarkDirty();
        }

        /// <summary>The best-known style for an area, falling back to the overall best, then Auto Walk's defaults.</summary>
        private static AutopilotMemory.GaitRecord GetRecord(long cell)
        {
            if (AutopilotMemory.gaits.TryGetValue(cell, out AutopilotMemory.GaitRecord record))
                return record;

            if (AutopilotMemory.gaits.TryGetValue(AutopilotMemory.GlobalGaitKey, out AutopilotMemory.GaitRecord global))
                return new AutopilotMemory.GaitRecord { parameters = (float[])global.parameters.Clone() };

            return new AutopilotMemory.GaitRecord { parameters = (float[])Default.Clone() };
        }

        private static AutopilotMemory.GaitRecord GetOrCreateRecord(long cell)
        {
            if (!AutopilotMemory.gaits.TryGetValue(cell, out AutopilotMemory.GaitRecord record))
                AutopilotMemory.gaits[cell] = record = GetRecord(cell);

            return record;
        }

        private static float[] Mutate(float[] parameters)
        {
            float[] mutated = (float[])parameters.Clone();

            // Change one or two settings at a time so it's clear which change helped
            int changes = Random.value < 0.5f ? 1 : 2;
            for (int i = 0; i < changes; i++)
            {
                int index = Random.Range(0, ParameterCount);
                mutated[index] += Random.Range(-1f, 1f) * (Max[index] - Min[index]) * MutationSize;
            }

            return Clamp(mutated);
        }
    }
}
