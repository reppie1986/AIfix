using HarmonyLib;
using Verse;
using UnityEngine;

namespace AIRobot_TeleportFix
{
    public class AIRobotMod : Mod
    {
        // This holds the mod settings instance
        public static TeleportFixModSettings Settings;

        public AIRobotMod(ModContentPack content) : base(content)
        {
            // Load mod settings
            Settings = GetSettings<TeleportFixModSettings>();

            // Apply Harmony patch
            var harmony = new Harmony("you.AIFix");
            harmony.PatchAll();
            Log.Message("[AIRobot] TeleportFix patch loaded.");
        }

        // Category name in Mod Settings
        public override string SettingsCategory() => "AI Robot Teleport Fix";

        // Draw the actual settings menu
        public override void DoSettingsWindowContents(Rect inRect)
        {
            Listing_Standard listing = new Listing_Standard();
            listing.Begin(inRect);

            listing.Label($"Teleport timeout (in ticks): {Settings.timeoutTicks}");

            // - Settings.timeoutTicks = (int)listing.Slider(Settings.timeoutTicks, 30, 600); // old: no save trigger
            // + int oldVal = Settings.timeoutTicks;
            // + Settings.timeoutTicks = (int)listing.Slider(Settings.timeoutTicks, 30, 600);
            // + if (Settings.timeoutTicks != oldVal)
            // +     WriteSettings();
            int oldVal = Settings.timeoutTicks;
            Settings.timeoutTicks = (int)listing.Slider(Settings.timeoutTicks, 30, 600);
            if (Settings.timeoutTicks != oldVal)
                WriteSettings();

            listing.End();
        }

        // + Ensure settings save when changed
        public override void WriteSettings()
        {
            base.WriteSettings();
            Settings.Write();
        }
    }
}