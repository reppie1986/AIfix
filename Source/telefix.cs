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
                if (pawnsStuckOnWrongLevel.ContainsKey(pawn)) pawnsStuckOnWrongLevel.Remove(pawn);
                if (pawnsLowBatteryRecall.ContainsKey(pawn)) pawnsLowBatteryRecall.Remove(pawn);
                if (cachedRobotHomeMaps.ContainsKey(pawn)) cachedRobotHomeMaps.Remove(pawn);
                return;
            }

            Map homeMap = GetRobotsHomeMap(robotInstance);
            if (homeMap == null)
            {
                if (pawnsStuckOnWrongLevel.ContainsKey(pawn)) pawnsStuckOnWrongLevel.Remove(pawn);
                if (pawnsLowBatteryRecall.ContainsKey(pawn)) pawnsLowBatteryRecall.Remove(pawn);
                if (cachedRobotHomeMaps.ContainsKey(pawn)) cachedRobotHomeMaps.Remove(pawn);
                return;
            }

            float lowBatteryThreshold = 0.20f;
            bool isLowBattery = robotInstance.needs != null && robotInstance.needs.rest != null && robotInstance.needs.rest.CurLevel < lowBatteryThreshold;
            bool hasInterruptibleJob = pawn.jobs != null && pawn.jobs.curJob != null && pawn.jobs.curJob.def == JobDefOf.Wait;
            bool isCurrentlyWorking = pawn.jobs != null && pawn.jobs.curJob != null && !hasInterruptibleJob;

            if (pawn.Map == homeMap)
            {
                pawnsStuckOnWrongLevel.Remove(pawn);
                pawnsLowBatteryRecall.Remove(pawn);
                return;
            }

            // Case 1: Low Battery Recall
            if (isLowBattery)
            {
                if (!pawnsLowBatteryRecall.ContainsKey(pawn))
                    pawnsLowBatteryRecall[pawn] = GenTicks.TicksGame;

                int lowBatteryStartTime = pawnsLowBatteryRecall[pawn];
                int ticksLowBattery = GenTicks.TicksGame - lowBatteryStartTime;

                if (isCurrentlyWorking && ticksLowBattery < AIRobotMod.Settings.timeoutTicks)
                {
                    if (pawn.IsHashIntervalTick(2500))
                        Log.Message($"[AIRobot] TeleportFix: '{pawn.Name.ToStringShort}' is low battery and working. Deferring recall ({ticksLowBattery}/{AIRobotMod.Settings.timeoutTicks}).");
                    return;
                }

                if (ticksLowBattery < AIRobotMod.Settings.timeoutTicks)
                    return;

                pawnsLowBatteryRecall.Remove(pawn);
                PerformTeleport(pawn, homeMap);
                return;
            }

            // Case 2: Overreach Recall
            if (!isLowBattery)
            {
                if (!pawnsStuckOnWrongLevel.ContainsKey(pawn))
                {
                    pawnsStuckOnWrongLevel[pawn] = GenTicks.TicksGame;
                    return;
                }

                int stuckStartTime = pawnsStuckOnWrongLevel[pawn];
                int ticksStuck = GenTicks.TicksGame - stuckStartTime;

                if (ticksStuck < AIRobotMod.Settings.timeoutTicks)
                    return;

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

            Thing preferredStair = allStairs.Any() ? allStairs.RandomElement() : null;
            IntVec3 teleportPos;

            if (preferredStair == null)
            {
                teleportPos = CellFinderLoose.RandomCellWith(c =>
                    c.Walkable(targetHomeMap) &&
                    !c.GetThingList(targetHomeMap).Any(t => t.def == ThingDefOf.Fire), targetHomeMap);
            }
            else teleportPos = preferredStair.Position;

            pawn.DeSpawn();
            GenSpawn.Spawn(pawn, teleportPos, targetHomeMap, Rot4.South, WipeMode.Vanish);
            Log.Message($"[AIRobot] TeleportFix: '{pawn.Name.ToStringShort}' teleported to {teleportPos} on home map {targetHomeMap}.");
        }

        private static Map GetRobotsHomeMap(X2_AIRobot robotPawn)
        {
            if (cachedRobotHomeMaps.TryGetValue(robotPawn, out Map cachedMap) && cachedMap == robotPawn.Map)
                return cachedMap;

            X2_Building_AIRobotRechargeStation rechargeStation = robotPawn.rechargeStation;
            Map determinedMap = null;

            if (rechargeStation != null && !rechargeStation.DestroyedOrNull() && rechargeStation.Spawned)
            {
                determinedMap = rechargeStation.Map;
                cachedRobotHomeMaps[robotPawn] = determinedMap;
                return determinedMap;
            }

            determinedMap = Find.Maps.FirstOrDefault(m => m.Level() == 0);
            cachedRobotHomeMaps[robotPawn] = determinedMap;
            return determinedMap;
        }
    }
}