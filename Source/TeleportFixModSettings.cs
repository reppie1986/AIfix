using Verse;

namespace AIRobot_TeleportFix
{
    public class TeleportFixModSettings : ModSettings
    {
        public int timeoutTicks = 150; // Default: 2.5 seconds

        public override void ExposeData()
        {
            // + base.ExposeData();
            base.ExposeData();
            
            // - Scribe_Values.Look(ref timeoutTicks, "timeoutTicks", 150);
            // + Scribe_Values.Look(ref timeoutTicks, "timeoutTicks", 150);
            Scribe_Values.Look(ref timeoutTicks, "timeoutTicks", 150);
        }
    }
}
