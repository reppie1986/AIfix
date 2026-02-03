// + // Diff: Added for clarity in explaining changes
// - // Diff: Removed for clarity in explaining changes

using HarmonyLib;
using Verse;
using Verse.AI;
using AIRobot;
using MultiFloors;
using System.Collections.Generic;
using System.Linq;
using RimWorld;

namespace AIRobot_TeleportFix
{
    [HarmonyPatch(typeof(X2_AIRobot), "Tick")]
    public static class TeleportFixPatch
    {
        private static Dictionary<Pawn, int> pawnsStuckOnWrongLevel = new Dictionary<Pawn, int>();
        private static Dictionary<Pawn, int> pawnsLowBatteryRecall = new Dictionary<Pawn, int>();
        private static Dictionary<Pawn, Map> cachedRobotHomeMaps = new Dictionary<Pawn, Map>();

        public static void Postfix(X2_AIRobot __instance)
        {
            Pawn pawn = __instance;
            X2_AIRobot robotInstance = __instance;

            // --- Step 1: Preliminary Checks & State Management ---

            if (pawn == null || pawn.Map == null || pawn.Destroyed || !pawn.Spawned)
            {
                if (pawnsStuckOnWrongLevel.ContainsKey(pawn)) pawnsStuckOnWrongLevel.Remove(pawn);
                if (pawnsLowBatteryRecall.ContainsKey(pawn)) pawnsLowBatteryRecall.Remove(pawn);
                if (cachedRobotHomeMaps.ContainsKey(pawn)) cachedRobotHomeMaps.Remove(pawn);
                return;
            }

            bool isAIRobotType = pawn.def.defName == "AIRobot_Hauler_V" ||
                                 pawn.def.defName == "RPP_Bot_Omni_V" ||
                                 pawn.def.defName == "AIRobot_Cleaner_V" ||
                                 pawn.def.defName == "RPP_Bot_Crafter_V";

            if (!isAIRobotType)
            {
                if (pawnsStuckOnWrongLevel.ContainsKey(pawn)) { pawnsStuckOnWrongLevel.Remove(pawn); }
                if (pawnsLowBatteryRecall.ContainsKey(pawn)) { pawnsLowBatteryRecall.Remove(pawn); }
                if (cachedRobotHomeMaps.ContainsKey(pawn)) { cachedRobotHomeMaps.Remove(pawn); }
                return;
            }

            Map homeMap = GetRobotsHomeMap(robotInstance);

            if (homeMap == null)
            {
     //           Log.Error($"[AIRobot] TeleportFix: CRITICAL: Could not determine ANY home map for robot '{pawn.Name.ToStringShort}' ({pawn.def.defName}). Cannot proceed with teleport check.");
                if (pawnsStuckOnWrongLevel.ContainsKey(pawn)) { pawnsStuckOnWrongLevel.Remove(pawn); }
                if (pawnsLowBatteryRecall.ContainsKey(pawn)) { pawnsLowBatteryRecall.Remove(pawn); }
                if (cachedRobotHomeMaps.ContainsKey(pawn)) { cachedRobotHomeMaps.Remove(pawn); }
                return;
            }

            float lowBatteryThreshold = 0.20f; // 20%
            bool isLowBattery = robotInstance.needs != null && robotInstance.needs.rest != null && robotInstance.needs.rest.CurLevel < lowBatteryThreshold;

            bool hasInterruptibleJob = pawn.jobs != null && pawn.jobs.curJob != null &&
                                       pawn.jobs.curJob.def == JobDefOf.Wait;

            bool isCurrentlyWorking = pawn.jobs != null && pawn.jobs.curJob != null && !hasInterruptibleJob;


            // --- Clear Timers if robot is home ---
            if (pawn.Map == homeMap)
            {
                if (pawnsStuckOnWrongLevel.ContainsKey(pawn))
                {
             //       Log.Message($"[AIRobot] TeleportFix: '{pawn.Name.ToStringShort}' is no longer stuck or returned to its home map ({homeMap.ToString()}). Clearing stuck timer.");
                    pawnsStuckOnWrongLevel.Remove(pawn);
                }
                if (pawnsLowBatteryRecall.ContainsKey(pawn))
                {
          //          Log.Message($"[AIRobot] TeleportFix: '{pawn.Name.ToStringShort}' is no longer low battery or is on home map. Clearing low battery timer.");
                    pawnsLowBatteryRecall.Remove(pawn);
                }
                return; // Robot is home, no intervention needed.
            }

            // --- At this point: Robot is NOT on its home map. ---

            // --- Case 1: Low Battery Recall (Priority 1) ---
            if (isLowBattery) // It's low battery AND not home
            {
                // Start tracking low battery time.
                if (!pawnsLowBatteryRecall.ContainsKey(pawn))
                {
                    pawnsLowBatteryRecall[pawn] = GenTicks.TicksGame;
           //         Log.Message($"[AIRobot] TeleportFix: '{pawn.Name.ToStringShort}' on map '{pawn.Map.ToString()}' is at {robotInstance.needs.rest.CurLevel:P0} battery. Starting low battery recall timer ({AIRobotMod.Settings.timeoutTicks} ticks).");
                }

                int lowBatteryStartTime = pawnsLowBatteryRecall[pawn];
                int ticksLowBattery = GenTicks.TicksGame - lowBatteryStartTime;

                // If still working on a job, AND low battery timer has NOT expired, log deferral and return.
                if (isCurrentlyWorking && ticksLowBattery < AIRobotMod.Settings.timeoutTicks)
                {
                    // + // Diff: Retained IsHashIntervalTick to reduce log spam for deferred recall
                    if (pawn.IsHashIntervalTick(2500))
                    {
                        Log.Message($"[AIRobot] TeleportFix: '{pawn.Name.ToStringShort}' is low battery ({robotInstance.needs.rest.CurLevel:P0}) and has active job ('{pawn.jobs.curJob.def.label ?? "N/A"}'). Deferring recall. Timer: {ticksLowBattery} / {AIRobotMod.Settings.timeoutTicks} ticks.");
                    }
                    return;
                }

                // If we reach here, either:
                // 1. Not currently working (no active job to interrupt).
                // 2. Low battery timer *has expired* (forcing interruption regardless of active job).

                if (ticksLowBattery < AIRobotMod.Settings.timeoutTicks)
                {
                    return;
                }

                // Timeout reached (or no active job), perform low battery teleport.
           //     Log.Message($"[AIRobot] TeleportFix: '{pawn.Name.ToStringShort}' on map '{pawn.Map.ToString()}' has been low battery for {ticksLowBattery} ticks. Initiating low battery teleport to home map.");
                pawnsLowBatteryRecall.Remove(pawn);
                PerformTeleport(pawn, homeMap);
                return;
            }

            // --- Case 2: Overreached/Uncontrollable Recall (Priority 2, if not low battery) ---
            // Only process if NOT low battery AND NOT home map.
            if (!isLowBattery)
            {
                // If robot has an active job, log deferral and return. (Timer will not start for stuck check).
               /* if (isCurrentlyWorking)
                {
                    // + // Diff: Retained IsHashIntervalTick to reduce log spam for deferred stuck check
                    if (pawn.IsHashIntervalTick(2500))
                    {
                        Log.Message($"[AIRobot] TeleportFix: '{pawn.Name.ToStringShort}' on wrong map, not low battery, but has active job ('{pawn.jobs.curJob.def.label ?? "N/A"}'). Deferring stuck check.");
                    }
                    return;
                }
				*/

                // If we reach here, robot is NOT low battery, NOT home, AND NOT actively working.
                // This means it's truly stuck or idle in a wrong location.
                if (!pawnsStuckOnWrongLevel.ContainsKey(pawn))
                {
                    pawnsStuckOnWrongLevel[pawn] = GenTicks.TicksGame;
                //    Log.Message($"[AIRobot] TeleportFix: '{pawn.Name.ToStringShort}' on map '{pawn.Map.ToString()}' is now stuck/overreached (home map: '{homeMap.ToString()}'). Starting {AIRobotMod.Settings.timeoutTicks} tick timer.");
                    return;
                }

                int stuckStartTime = pawnsStuckOnWrongLevel[pawn];
                int ticksStuck = GenTicks.TicksGame - stuckStartTime;

                if (ticksStuck < AIRobotMod.Settings.timeoutTicks)
                {
                    return;
                }

                // Timeout reached, perform stuck/overreach teleport.
           //     Log.Message($"[AIRobot] TeleportFix: '{pawn.Name.ToStringShort}' on map '{pawn.Map.ToString()}' has been stuck for {ticksStuck} ticks. Initiating teleport to home map.");
                pawnsStuckOnWrongLevel.Remove(pawn);
                PerformTeleport(pawn, homeMap);
                return;
            }
        }

        private static void PerformTeleport(Pawn pawn, Map targetHomeMap)
        {
            List<Thing> allStairs = targetHomeMap.listerThings.ThingsInGroup(ThingRequestGroup.Everything)
                                                .Where(t => t.def.defName == "MF_StairExit" || t.def.defName == "MF_DownStair")
                                                .ToList();

            Thing preferredStair = null;
            if (allStairs != null && allStairs.Any())
            {
                preferredStair = allStairs.RandomElement();
            }

            IntVec3 teleportPos;

            if (preferredStair == null)
            {
               // Log.Warning($"[AIRobot] TeleportFix: Could not find any stairs on home map '{targetHomeMap.ToString()}' for '{pawn.Name.ToStringShort}'. Teleporting to a random walkable cell instead.");

                teleportPos = CellFinderLoose.RandomCellWith((IntVec3 c) =>
                    c.Walkable(targetHomeMap) &&
                    !c.GetThingList(targetHomeMap).Any(t => t.def == ThingDefOf.Fire), targetHomeMap);

               // if (teleportPos == IntVec3.Invalid)
            //    {
               //     Log.Error($"[AIRobot] TeleportFix: Could not find any walkable cell on home map '{targetHomeMap.ToString()}' for '{pawn.Name.ToStringShort}'. Teleportation failed.");
               //     return;
              //  }
            }
            else
            {
                teleportPos = preferredStair.Position;
            }

            pawn.DeSpawn();
            GenSpawn.Spawn(pawn, teleportPos, targetHomeMap, Rot4.South, WipeMode.Vanish);
            Log.Message($"[AIRobot] TeleportFix: '{pawn.Name.ToStringShort}' was successfully teleported (DeSpawn/Spawn) to {teleportPos} on its home map ({targetHomeMap.ToString()}).");
        }

        // + // Diff: Optimized GetRobotsHomeMap with caching for better performance in larger setups and added log interval.
        private static Map GetRobotsHomeMap(X2_AIRobot robotPawn)
        {
            // + // Diff: Check if home map is already cached and current map matches.
            // + // Diff: Only re-evaluate full lookup less frequently for stable/cached links.
            if (cachedRobotHomeMaps.TryGetValue(robotPawn, out Map cachedMap) && cachedMap == robotPawn.Map)
            {
                // + // Diff: Log that cached map is being used (less frequent to avoid spam).
        //        if (robotPawn.IsHashIntervalTick(2500)) Log.Message($"[AIRobot] GetRobotsHomeMap: Robot '{robotPawn.Name.ToStringShort}' using cached home map: {cachedMap.ToString()}");
                return cachedMap;
            }

            X2_Building_AIRobotRechargeStation rechargeStation = robotPawn.rechargeStation;

            Map determinedMap = null;

            if (rechargeStation != null && !rechargeStation.DestroyedOrNull() && rechargeStation.Spawned)
            {
                determinedMap = rechargeStation.Map;
                cachedRobotHomeMaps[robotPawn] = determinedMap;
                // + // Diff: Log successful determination (less frequent).
   //             if (robotPawn.IsHashIntervalTick(2500)) Log.Message($"[AIRobot] GetRobotsHomeMap: Robot '{robotPawn.Name.ToStringShort}' home map successfully determined from base station: {determinedMap.ToString()}");
                return determinedMap;
            }

            // + // Diff: Fallback if recharge station is invalid (null, destroyed, or unspawned).
            // + // Diff: Log warning with reduced frequency.
    //        if (robotPawn.IsHashIntervalTick(2500)) Log.Warning($"[AIRobot] GetRobotsHomeMap: Robot '{robotPawn.Name.ToStringShort}' has invalid rechargeStation link (null/destroyed/not spawned). Assuming ground map (Z-level 0) as fallback home.");
            determinedMap = Find.Maps.FirstOrDefault(m => m.Level() == 0);

            cachedRobotHomeMaps[robotPawn] = determinedMap;

            return determinedMap;
        }
    }
}